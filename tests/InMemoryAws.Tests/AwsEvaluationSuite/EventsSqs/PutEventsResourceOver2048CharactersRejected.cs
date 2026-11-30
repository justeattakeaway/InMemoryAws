// Translated from behavioral/events__sqs/check_put_events_resource_over_2048_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-resource-over-2048-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsResourceOver2048CharactersRejected
{
    private const string Check = "put-events-resource-over-2048-characters-rejected";
    private const string Source = "sim2real.resource.bounds";

    /// <summary>
    /// A Resources entry of 2049 characters fails PutEvents and nothing is routed, while an entry of
    /// exactly 2048 characters and an empty one are accepted and reach the target unchanged.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-resource-over-2048-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-xsvc-res-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-res-rule-");
        var queue = FidelityContext.UniqueName("sim2real-xsvc-res-q-");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["sink"] }), NotFound));
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "sink", Arn = queueArn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(put)}");

        var tooLong = new string('r', 2049);
        var refusedTag = FidelityContext.UniqueName("over-");
        var (code, message) = await Refusal(() => events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                new PutEventsRequestEntry
                {
                    Source = Source,
                    DetailType = "bounds",
                    Detail = Dumps(new JsonObject { ["tag"] = refusedTag }),
                    Resources = [tooLong],
                    EventBusName = bus,
                },
            ],
        }));
        var expected =
            $"1 validation error detected: Value '[{tooLong}]' at 'entries.1.member.resources' " +
            "failed to satisfy constraint: Member must satisfy constraint: " +
            "[Member must have length less than or equal to 2048, " +
            "Member must have length greater than or equal to 0]";
        Ensure(
            (code, message) == ("ValidationException", expected),
            $"a 2049-character resource gave {Repr(code)} with message ending {Repr(Tail(message ?? "", 220))}, expected ValidationException ending {Repr(Tail(expected, 220))}");

        var atLimit = new string('a', 2048);
        var acceptedTag = FidelityContext.UniqueName("edge-");
        var entry = new PutEventsRequestEntry
        {
            Source = Source,
            DetailType = "bounds",
            Detail = Dumps(new JsonObject { ["tag"] = acceptedTag }),
            Resources = [atLimit, ""],
            EventBusName = bus,
        };
        var seen = new List<JsonObject>();
        JsonObject? delivered = null;

        // The new rule can take a few seconds to start matching; resend a bounded number of times.
        for (var i = 0; i < 8; i++)
        {
            var sent = await events.PutEventsAsync(new PutEventsRequest { Entries = [entry] });
            Ensure(sent.FailedEntryCount == 0, $"the 2048-character entry failed: {EntriesRepr(sent)}");
            var deadline = FidelityTime.StartNew();
            while (delivered is null && deadline.Elapsed.TotalSeconds < 15)
            {
                foreach (var ev in await Drain(ctx, url))
                {
                    seen.Add(ev);
                    if (TagOf(ev) == acceptedTag)
                    {
                        delivered = ev;
                    }
                }
            }

            if (delivered is not null)
            {
                break;
            }
        }

        Ensure(delivered is not null, $"no accepted event arrived after 8 sends; saw {seen.Count} other(s)");
        var resources = delivered["resources"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
        Ensure(resources.SequenceEqual([atLimit, ""]), $"delivered resources have lengths {Repr(resources.Select(r => r.Length).ToList())}, expected [2048, 0]");

        // Delivery of the accepted event bounds the refused one, which was sent earlier on the same rule.
        var refusedSeen = seen.Where(ev => TagOf(ev) == refusedTag).ToList();
        Ensure(refusedSeen.Count == 0, $"the refused event was routed {refusedSeen.Count} time(s)");
    }

    private static string Tail(string s, int n) => s.Length <= n ? s : s[^n..];

    private static string? TagOf(JsonObject ev) => ev["detail"]?["tag"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>One long-poll receive, deleting and returning the parsed event bodies.</summary>
    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
        var bodies = new List<JsonObject>();
        foreach (var m in got.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            bodies.Add(Parse(m.Body));
        }

        return bodies;
    }
}
