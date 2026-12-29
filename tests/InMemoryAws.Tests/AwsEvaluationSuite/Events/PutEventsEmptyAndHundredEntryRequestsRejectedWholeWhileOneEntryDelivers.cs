// Translated from behavioral/events/check_put_events_empty_and_hundred_entry_requests_rejected_whole_while_one_entry_delivers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-empty-and-hundred-entry-requests-rejected-whole-while-one-entry-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsEmptyAndHundredEntryRequestsRejectedWholeWhileOneEntryDelivers
{
    private const string Check = "put-events-empty-and-hundred-entry-requests-rejected-whole-while-one-entry-delivers";
    private const string DetailType = "sim2real-count";
    private const string TargetId = "count-queue";
    private const int ModelMax = 10;
    private const int LargeBatch = 100;

    /// <summary>
    /// PutEvents takes 1 to 10 entries: an empty request and a 100-entry one are each refused with
    /// a ValidationException and deliver nothing, while a single entry on the same rule is delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/APIReference/API_PutEvents.html
    /// </summary>
    [Test]
    [DisplayName("events.put-events-empty-and-hundred-entry-requests-rejected-whole-while-one-entry-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var queue = await NewQueue(ctx, "sim2real-count-q-", Check, goneCodes: QueueGoneCodes);
        var (bus, _) = await NewBus(ctx, "sim2real-count-bus-", Check);
        var source = FidelityContext.UniqueName("sim2real.count.");
        var (rule, ruleArn) = await NewRule(
            ctx, bus, "sim2real-count-rule-", EventsEveryEventControl.SourceOnly(source), tagValue: null, state: RuleState.ENABLED);
        await Point(ctx, bus, rule, ruleArn, queue, TargetId, "PutTargets refused the queue", sid: "CountRuleSends");

        var delivered = new Dictionary<string, string?>();

        // Receive once, keep each delivered detail tag by event id, and delete what was read.
        async Task Collect(double secondsLeft)
        {
            foreach (var env in await Pull(ctx, queue.Url, WaitWithin(secondsLeft)))
            {
                delivered[env["id"]!.GetValue<string>()] = (string?)env["detail"]!["tag"];
            }
        }

        // A rule's new target may miss the first events, so probe until one probe event is delivered;
        // the slowest successful probe sets how long the refused requests' absence is held.
        var probeIds = new HashSet<string>();
        var latency = 0.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var started = FidelityTime.StartNew();
            var probe = await Put(ctx, Entry(bus, source, $"probe-{attempt}"));
            Ensure(probe.FailedEntryCount == 0, $"a probe event was refused: {EventsFidelity.EntriesRepr(probe)}");
            probeIds.Add(EventId(probe.Entries[0], $"probe event {attempt}"));
            while (started.Elapsed.TotalSeconds < 10.0 && !probeIds.Overlaps(delivered.Keys))
            {
                await Collect(10.0 - started.Elapsed.TotalSeconds);
            }

            if (probeIds.Overlaps(delivered.Keys))
            {
                latency = started.Elapsed.TotalSeconds;
                break;
            }
        }

        Ensure(probeIds.Overlaps(delivered.Keys), $"none of {probeIds.Count} probe events reached the queue");

        var got = await Refusal(ctx, []);
        (string?, string?) empty = (
            "ValidationException",
            "1 validation error detected: Value '[]' at 'entries' failed to satisfy constraint: " +
            "Member must have length greater than or equal to 1");
        Ensure(got == empty, $"an empty Entries list must be refused with {Repr(empty)}, got {Repr(got)}");

        var batch = Enumerable.Range(0, LargeBatch).Select(i => Entry(bus, source, FidelityContext.UniqueName($"batch-{i}-"))).ToList();
        var refusedTags = batch.Select(e => e.Detail).ToHashSet();
        got = await Refusal(ctx, batch);
        var echoed = string.Join(", ", batch.Select(AsEchoed));
        Ensure(
            got == ("ValidationException",
                $"1 validation error detected: Value '[{echoed}]' at 'entries' failed to satisfy " +
                $"constraint: Member must have length less than or equal to {ModelMax}"),
            $"a {LargeBatch}-entry request must be refused with ValidationException and the " +
            $"{ModelMax}-entry bound; got code {Repr(got.Code)} and a message of {got.Message.Length} characters " +
            $"ending {Repr(got.Message[^Math.Min(160, got.Message.Length)..])}");

        var single = Entry(bus, source, FidelityContext.UniqueName("single-"));
        var sent = await Put(ctx, single);
        Ensure(
            sent.FailedEntryCount == 0 && sent.Entries.Count == 1,
            $"a one-entry request must be accepted, got {EventsFidelity.EntriesRepr(sent)}");
        var singleId = EventId(sent.Entries[0], "the one-entry request");

        // Hold the queue open past the single entry's arrival, sized off the probe's latency, so a
        // refused entry delivered late is caught.
        var hold = FidelityTime.StartNew();
        var holdFor = Math.Max(15.0, 3.0 * latency);
        var arriveWithin = Math.Max(5.0, Math.Min(120.0, ctx.TimeLeftSeconds - 60.0));
        while (!delivered.ContainsKey(singleId) || hold.Elapsed.TotalSeconds < holdFor)
        {
            if (!delivered.ContainsKey(singleId) && hold.Elapsed.TotalSeconds >= arriveWithin)
            {
                throw Fail("the one-entry request's event never reached the queue");
            }

            await Collect(Math.Max(holdFor - hold.Elapsed.TotalSeconds, 1.0));
        }

        Ensure(
            delivered[singleId] == (string?)Parse(single.Detail)["tag"],
            $"the one-entry event arrived with tag {Repr(delivered[singleId])}");
        var leaked = delivered.Values.Where(t => t is not null && refusedTags.Contains(DetailOf(t))).ToList();
        Ensure(leaked.Count == 0, $"{leaked.Count} entr(ies) of the refused {LargeBatch}-entry request reached the target");
    }

    /// <summary>The (code, message) PutEvents refuses the entries with; the .NET SDK sends an empty list as it is.</summary>
    private static async Task<(string? Code, string Message)> Refusal(FidelityContext ctx, List<PutEventsRequestEntry> entries)
    {
        var (code, message) = await EventsFidelity.Refusal(
            () => ctx.Events.PutEventsAsync(new PutEventsRequest { Entries = entries }),
            result => $"the request was expected to be refused but was accepted: {EventsFidelity.EntriesRepr(result)}");
        return (code, message ?? "");
    }

    /// <summary>The EventId PutEvents returned for one accepted entry, which is a lower-case UUID.</summary>
    private static string EventId(PutEventsResultEntry entry, string what)
    {
        Ensure(IsEventId(entry.EventId), $"{what} came back with EventId {Repr(entry.EventId)}, not a lower-case UUID");
        return entry.EventId;
    }

    private static PutEventsRequestEntry Entry(string bus, string source, string tag) => new()
    {
        EventBusName = bus, Source = source, DetailType = DetailType, Detail = DetailOf(tag),
    };

    private static string DetailOf(string tag) => Dumps(new JsonObject { ["tag"] = tag });

    /// <summary>One entry as the length refusal echoes it back, from the fields this check sent.</summary>
    private static string AsEchoed(PutEventsRequestEntry entry) =>
        $"PutEventsRequestEntry(time=null, source={entry.Source}, resources=null, detailType={entry.DetailType}, " +
        $"eventGroupId=null, detail={entry.Detail}, eventBusName={entry.EventBusName}, traceHeader=null, " +
        "kmsKeyIdentifier=null, internalMetadata=null)";
}
