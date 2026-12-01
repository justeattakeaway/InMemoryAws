// Translated from behavioral/events__sqs/check_events_long_and_pattern_withholds_events_missing_only_its_last_field.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-long-and-pattern-withholds-events-missing-only-its-last-field</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsLongAndPatternWithholdsEventsMissingOnlyItsLastField
{
    private const string Check = "events-long-and-pattern-withholds-events-missing-only-its-last-field";
    private const int Fields = 64;
    private const string DetailType = "ledger.entry.posted";

    /// <summary>One distinct required value per detail field, keyed f00..f63.</summary>
    private static JsonObject FieldValues(string token)
    {
        var values = new JsonObject();
        for (var i = 0; i < Fields; i++)
        {
            values[$"f{i:00}"] = $"{token}-v{i:00}";
        }

        return values;
    }

    /// <summary>
    /// A 64-field pattern ANDs every field: an event differing only in the last field, or lacking it,
    /// is withheld while the fully matching event from the same batch is delivered, and repairing that
    /// one field delivers it.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-long-and-pattern-withholds-events-missing-only-its-last-field")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-xsvc-andbus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var queue = FidelityContext.UniqueName("sim2real-xsvc-andq-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var source = FidelityContext.UniqueName("sim2real.xsvc.ledger.");
        var required = FieldValues(FidelityContext.UniqueName("t"));
        var detailPattern = new JsonObject();
        foreach (var (k, v) in required)
        {
            detailPattern[k] = new JsonArray(v!.DeepClone());
        }

        var pattern = Dumps(new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail-type"] = new JsonArray(DetailType),
            ["detail"] = detailPattern,
        });
        var rule = FidelityContext.UniqueName("sim2real-xsvc-andrule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = pattern, State = RuleState.ENABLED, Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var stored = (await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus })).EventPattern;
        Ensure(PyEqual(JsonNode.Parse(stored), JsonNode.Parse(pattern)), $"the stored pattern differs from the {pattern.Length}-character one sent: {Repr(stored[..Math.Min(200, stored.Length)])}");

        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new()
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Sid"] = "RuleSends",
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = queueArn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } },
                    }),
                }),
            },
        });

        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "ledger-queue", Arn = queueArn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["ledger-queue"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"the queue target was refused: {FailedTargets(put)}");

        var last = $"f{Fields - 1:00}";
        var wrongLast = (JsonObject)required.DeepClone();
        wrongLast[last] = required[last]!.GetValue<string>() + "x";
        var noLast = (JsonObject)required.DeepClone();
        noLast.Remove(last);

        PutEventsRequestEntry Entry(string marker, JsonObject fields)
        {
            var detail = (JsonObject)fields.DeepClone();
            detail["marker"] = marker;
            return new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = DetailType, Detail = Dumps(detail) };
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest { Entries = [Entry("full", required), Entry("wrong-last", wrongLast), Entry("no-last", noLast)] });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        var (latency, seen) = await CollectUntil(ctx, url, "full");

        // the fully matching event from the same batch bounds how long a wrongly matched one would take
        seen.AddRange(await CollectFor(ctx, url, Math.Max(10.0, 3 * latency)));
        var markers = Sorted(seen.Select(Marker).ToHashSet());
        Ensure(markers.SequenceEqual(["full"]), $"delivered markers were {Repr(markers)}, expected only ['full']");
        var full = seen.First(b => Marker(b) == "full");
        var fullDetail = full["detail"]!.AsObject();
        Ensure(
            required.All(kv => fullDetail.ContainsKey(kv.Key) && PyEqual(fullDetail[kv.Key], kv.Value)),
            $"the delivered detail lost fields: {Repr(Sorted(required.Select(kv => kv.Key).Where(k => !fullDetail.ContainsKey(k))))}");
        Ensure(
            (string?)full["source"] == source && (string?)full["detail-type"] == DetailType,
            $"delivered envelope was source={Repr(full["source"])} detail-type={Repr(full["detail-type"])}");

        var repaired = await events.PutEventsAsync(new PutEventsRequest { Entries = [Entry("repaired", required)] });
        Ensure(repaired.FailedEntryCount == 0, $"PutEvents refused: {EntriesRepr(repaired)}");
        var (_, after) = await CollectUntil(ctx, url, "repaired");
        var late = Sorted(after.Select(Marker).Where(m => m != "repaired").ToHashSet());
        Ensure(late.Count == 0, $"withheld events arrived after the repair: {Repr(late)}");
    }

    private static string Marker(JsonObject body) => body["detail"]!["marker"]!.GetValue<string>();

    /// <summary>Every message body one receive returns, deleted after reading.</summary>
    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        var bodies = new List<JsonObject>();
        foreach (var m in got)
        {
            bodies.Add(Parse(m.Body));
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return bodies;
    }

    /// <summary><c>(seconds, bodies)</c> once a body carrying <paramref name="marker"/> has arrived; raises at the budget.</summary>
    private static async Task<(double Seconds, List<JsonObject> Bodies)> CollectUntil(FidelityContext ctx, string url, string marker, double budgetS = 120.0)
    {
        var start = FidelityTime.StartNew();
        var seen = new List<JsonObject>();
        while (true)
        {
            seen.AddRange(await Drain(ctx, url));
            if (seen.Any(b => Marker(b) == marker))
            {
                return (start.Elapsed.TotalSeconds, seen);
            }

            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no {Repr(marker)} event arrived in {Repr(budgetS)}s; saw {Repr(Sorted(seen.Select(Marker).ToHashSet()))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Every body that arrives over <paramref name="windowS"/> seconds.</summary>
    private static async Task<List<JsonObject>> CollectFor(FidelityContext ctx, string url, double windowS)
    {
        var deadline = FidelityTime.StartNew();
        var seen = new List<JsonObject>();
        while (deadline.Elapsed.TotalSeconds < windowS)
        {
            seen.AddRange(await Drain(ctx, url));
        }

        return seen;
    }
}
