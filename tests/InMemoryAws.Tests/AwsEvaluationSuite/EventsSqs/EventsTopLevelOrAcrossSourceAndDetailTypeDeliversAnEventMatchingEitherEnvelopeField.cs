// Translated from behavioral/events__sqs/check_events_top_level_or_across_source_and_detail_type_delivers_an_event_matching_either_envelope_field.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-top-level-or-across-source-and-detail-type-delivers-an-event-matching-either-envelope-field</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsTopLevelOrAcrossSourceAndDetailTypeDeliversAnEventMatchingEitherEnvelopeField
{
    private const string Check = "events-top-level-or-across-source-and-detail-type-delivers-an-event-matching-either-envelope-field";
    private const string WantedType = "Payment Settled";
    private const string OtherType = "Payment Queued";

    /// <summary>
    /// A top-level $or whose branches name the envelope source and the detail-type delivers an event
    /// matching either branch or both; one matching neither, or naming both only inside its detail, is not.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-top-level-or-across-source-and-detail-type-delivers-an-event-matching-either-envelope-field")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (events, sqs) = (ctx.Events, ctx.Sqs);
        var wantedSrc = FidelityContext.UniqueName("sim2real-xsvc-pay-");
        var otherSrc = FidelityContext.UniqueName("sim2real-xsvc-ledger-");
        var bus = FidelityContext.UniqueName("sim2real-xsvc-bus-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-rule-");
        var cases = new (string Label, string Source, string DetailType, JsonObject Extra, bool Want)[]
        {
            ("source-branch", wantedSrc, OtherType, [], true),
            ("detail-type-branch", otherSrc, WantedType, [], true),
            ("both-branches", wantedSrc, WantedType, [], true),
            ("neither-branch", otherSrc, OtherType, [], false),
            ("both-only-in-detail", otherSrc, OtherType, new JsonObject { ["source"] = wantedSrc, ["detail-type"] = WantedType }, false),
            ("detail-type-lower-case", otherSrc, WantedType.ToLowerInvariant(), [], false),
        };
        var expected = cases.Where(c => c.Want).Select(c => c.Label).ToHashSet();
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-xsvc-q-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var qArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var pattern = new JsonObject
        {
            ["$or"] = new JsonArray(
                new JsonObject { ["source"] = new JsonArray(wantedSrc) },
                new JsonObject { ["detail-type"] = new JsonArray(WantedType) }),
        };
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, qArn, ruleArn);
        var @out = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "pay", Arn = qArn }] });
        Ensure(@out.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(@out)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["pay"] }), NotFound));
        var batch = cases.Select(c =>
        {
            var detail = new JsonObject { ["label"] = c.Label };
            foreach (var (key, value) in c.Extra)
            {
                detail[key] = value?.DeepClone();
            }

            return new PutEventsRequestEntry { EventBusName = bus, Source = c.Source, DetailType = c.DetailType, Detail = Dumps(detail) };
        }).ToList();

        var landed = new Dictionary<string, JsonNode>();
        var tries = 0;
        var clock = FidelityTime.StartNew();
        var last = 0.0;
        var end = clock.Elapsed.TotalSeconds + 180;

        // The new rule may not match the first events it is sent, so the batch goes again (five at most).
        while (!expected.IsSubsetOf(landed.Keys))
        {
            if (tries < 5 && (tries == 0 || clock.Elapsed.TotalSeconds - last > 30))
            {
                var res = await events.PutEventsAsync(new PutEventsRequest { Entries = batch });
                Ensure(res.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(res)}");
                tries++;
                last = clock.Elapsed.TotalSeconds;
            }

            foreach (var env in await Take(ctx, url))
            {
                landed[env["detail"]!["label"]!.GetValue<string>()] = env;
            }

            if (clock.Elapsed.TotalSeconds > end)
            {
                throw Fail($"delivered only {Repr(Sorted(landed.Keys))}; expected {Repr(Sorted(expected))}");
            }
        }

        var latency = clock.Elapsed.TotalSeconds - last;

        // Keep draining for three times the latency the delivered events took, to catch a late leak.
        var finish = clock.Elapsed.TotalSeconds + Math.Max(10.0, 3 * latency);
        while (clock.Elapsed.TotalSeconds < finish)
        {
            foreach (var env in await Take(ctx, url))
            {
                landed[env["detail"]!["label"]!.GetValue<string>()] = env;
            }
        }

        Ensure(
            landed.Keys.ToHashSet().SetEquals(expected),
            $"the envelope $or delivered {Repr(Sorted(landed.Keys))}; expected {Repr(Sorted(expected))}");
        foreach (var label in Sorted(expected))
        {
            var c = cases.First(x => x.Label == label);
            var env = landed[label];
            var head = (env["source"]?.GetValue<string>(), env["detail-type"]?.GetValue<string>());
            Ensure(
                head == (c.Source, c.DetailType),
                $"{label}: delivered as {Repr(env["source"])}/{Repr(env["detail-type"])}, put as {Repr(c.Source)}/{Repr(c.DetailType)}");
        }
    }

    /// <summary>Receive once (short wait), delete what came, and return the envelopes.</summary>
    private static async Task<List<JsonNode>> Take(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var reply = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        var envs = new List<JsonNode>();
        foreach (var msg in reply.Messages ?? [])
        {
            envs.Add(JsonNode.Parse(msg.Body)!);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        return envs;
    }
}
