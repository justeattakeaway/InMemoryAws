// Translated from behavioral/events__sqs/check_put_events_entry_event_bus_name_with_slash_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-entry-event-bus-name-with-slash-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsEntryEventBusNameWithSlashRejected
{
    private const string Check = "put-events-entry-event-bus-name-with-slash-rejected";
    private const string Source = "sim2real.put-events-bus-name";
    private const string BusPattern = "(arn:aws[\\w-]*:events:[a-z]+-[a-z]+-[\\w-]+:[0-9]{12}:event-bus\\/)?[\\.\\-_A-Za-z0-9]+";

    private static PutEventsRequestEntry Entry(string bus, string marker) => new()
    {
        Source = Source,
        DetailType = "bus-name-probe",
        Detail = Dumps(new JsonObject { ["marker"] = marker }),
        EventBusName = bus,
    };

    /// <summary>
    /// PutEvents refuses a whole batch when one entry's EventBusName holds a '/', so its valid
    /// sibling is not delivered either; sent alone, that sibling reaches the rule's queue.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-entry-event-bus-name-with-slash-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var sqs = ctx.Sqs;

        var queue = FidelityContext.UniqueName("sim2real-pebn-q-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var bus = FidelityContext.UniqueName("sim2real-pebn-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var rule = FidelityContext.UniqueName("sim2real-pebn-rule-");
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            State = RuleState.ENABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        var output = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "q", Arn = queueArn }] });
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["q"] }), NotFound));
        Ensure(output.FailedEntryCount == 0, $"the queue target was refused: {FailedTargets(output)}");

        var sent = await ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, "control")] });
        Ensure(sent.FailedEntryCount == 0, $"the control event was refused: {EntriesRepr(sent)}");
        var latency = await AwaitMarker(ctx, url, "control");

        var slashed = $"{bus}/x";
        var got = await Refusal(
            () => ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(slashed, "refused"), Entry(bus, "sibling")] }),
            result => $"the call was expected to be refused, yet it returned {EntriesRepr(result)}");
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{slashed}' at 'entries.1.member.eventBusName' " +
            $"failed to satisfy constraint: Member must satisfy regular expression pattern: {BusPattern}");
        Ensure(got == want, $"an entry bus name with '/' answered {Repr(got)}, expected {Repr(want)}");

        // Hold absence for three times the control's measured delivery latency, at least 10 s.
        var hold = FidelityTime.StartNew();
        var leaked = new List<string>();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            leaked.AddRange(await Markers(ctx, url));
        }

        Ensure(leaked.Count == 0, $"events from the refused batch reached the queue: {Repr(leaked)}");

        var resent = await ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, "sibling")] });
        Ensure(resent.FailedEntryCount == 0, $"the sibling sent alone was refused: {EntriesRepr(resent)}");
        await AwaitMarker(ctx, url, "sibling");
    }

    /// <summary>Markers of the events one short receive returns, deleting what it read.</summary>
    private static async Task<List<string>> Markers(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        var seen = new List<string>();
        foreach (var m in msgs)
        {
            seen.Add(JsonNode.Parse(m.Body)!["detail"]!["marker"]!.GetValue<string>());
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return seen;
    }

    /// <summary>Seconds until <paramref name="marker"/> arrives on the queue; raises when the budget runs out.</summary>
    private static async Task<double> AwaitMarker(FidelityContext ctx, string url, string marker, double budgetS = 120.0)
    {
        var start = FidelityTime.StartNew();
        while (true)
        {
            if ((await Markers(ctx, url)).Contains(marker))
            {
                return start.Elapsed.TotalSeconds;
            }

            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"event {Repr(marker)} never reached the queue in {Repr(budgetS)}s");
            }
        }
    }
}
