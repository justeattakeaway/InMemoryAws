// Translated from behavioral/events/check_put_events_identical_entries_each_get_their_own_event_id_and_each_is_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-identical-entries-each-get-their-own-event-id-and-each-is-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsIdenticalEntriesEachGetTheirOwnEventIdAndEachIsDelivered
{
    private const string Check = "put-events-identical-entries-each-get-their-own-event-id-and-each-is-delivered";
    private const string DetailType = "sim2real-twin";
    private const string TargetId = "twin-queue";

    /// <summary>
    /// PutEvents never merges identical entries: two byte-identical entries in one request and the
    /// same entry sent again each get a distinct EventId, and each reaches the target under its id.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-putevents.html
    /// </summary>
    [Test]
    [DisplayName("events.put-events-identical-entries-each-get-their-own-event-id-and-each-is-delivered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var queue = await NewQueue(ctx, "sim2real-twin-q-", Check, goneCodes: QueueGoneCodes);
        var (bus, _) = await NewBus(ctx, "sim2real-twin-bus-", Check);
        var source = FidelityContext.UniqueName("sim2real.twin.");
        var pattern = new JsonObject { ["source"] = new JsonArray(source), ["detail-type"] = new JsonArray(DetailType) };
        var (rule, ruleArn) = await NewRule(ctx, bus, "sim2real-twin-rule-", Dumps(pattern), tagValue: null, state: RuleState.ENABLED);
        await Point(ctx, bus, rule, ruleArn, queue, TargetId, "PutTargets refused the queue", sid: "TwinRuleSends");

        PutEventsRequestEntry Entry(JsonObject detail) => new() { EventBusName = bus, Source = source, DetailType = DetailType, Detail = Dumps(detail) };

        // Receive once, keep each delivered envelope by its event id, and delete what was read.
        var arrived = new Dictionary<string, JsonObject>();
        async Task Collect(double secondsLeft)
        {
            foreach (var env in await Pull(ctx, queue.Url, WaitWithin(secondsLeft)))
            {
                arrived.TryAdd(env["id"]!.GetValue<string>(), env);
            }
        }

        // A rule's new target may miss the first events, so probe until one probe event is delivered.
        var probeIds = new HashSet<string>();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var sent = await Put(ctx, Entry(new JsonObject { ["warm"] = attempt }));
            Ensure(sent.FailedEntryCount == 0, $"a probe event was refused: {EventsFidelity.EntriesRepr(sent)}");
            probeIds.Add(sent.Entries[0].EventId);
            var waited = FidelityTime.StartNew();
            while (waited.Elapsed.TotalSeconds < 10.0 && !probeIds.Overlaps(arrived.Keys))
            {
                await Collect(10.0 - waited.Elapsed.TotalSeconds);
            }

            if (probeIds.Overlaps(arrived.Keys))
            {
                break;
            }
        }

        Ensure(probeIds.Overlaps(arrived.Keys), $"none of {probeIds.Count} probe events reached the queue");

        var twinDetail = new JsonObject { ["order"] = FidelityContext.UniqueName("twin-"), ["qty"] = 2 };
        var pair = await Put(ctx, Entry(twinDetail), Entry(twinDetail));
        Ensure(
            pair.FailedEntryCount == 0 && pair.Entries.Count == 2,
            $"both identical entries must be accepted, got {EventsFidelity.EntriesRepr(pair)}");
        var again = await Put(ctx, Entry(twinDetail));
        Ensure(
            again.FailedEntryCount == 0 && again.Entries.Count == 1,
            $"the same entry sent again must be accepted, got {EventsFidelity.EntriesRepr(again)}");
        var ids = pair.Entries.Concat(again.Entries).Select(e => e.EventId).ToList();
        var malformed = ids.Where(i => !IsEventId(i)).ToList();
        Ensure(malformed.Count == 0, $"{malformed.Count} EventId(s) are not lower-case UUIDs: {Repr(malformed)}");
        var distinct = ids.ToHashSet();
        Ensure(distinct.Count == 3, $"three identical entries must get three distinct EventIds, got {distinct.Count} distinct");

        var deadline = Math.Max(5.0, Math.Min(120.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (!distinct.IsSubsetOf(arrived.Keys))
        {
            if (clock.Elapsed.TotalSeconds >= deadline)
            {
                throw Fail($"{distinct.Except(arrived.Keys).Count()} of the 3 identical events never reached the queue");
            }

            await Collect(deadline - clock.Elapsed.TotalSeconds);
        }

        var expected = Parse(Dumps(twinDetail));
        foreach (var eventId in ids)
        {
            var env = arrived[eventId];
            Ensure(
                (string?)env["source"] == source && (string?)env["detail-type"] == DetailType && JsonNode.DeepEquals(env["detail"], expected),
                "an identical event arrived with source/detail-type/detail " +
                $"{Repr((env["source"], env["detail-type"], env["detail"]))}, expected the entry sent");
        }
    }
}
