// Translated from behavioral/events/check_put_events_failed_entries_resubmitted_unchanged_rejected_again_until_corrected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-failed-entries-resubmitted-unchanged-rejected-again-until-corrected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsFailedEntriesResubmittedUnchangedRejectedAgainUntilCorrected
{
    private const string TagValue = "put-events-resubmit";
    private const double DeliveryBudgetS = 150.0;

    private static readonly string LongType = new('t', 129);

    private static readonly (string? Code, string? Message) TypeRefusal = (
        "InvalidArgument",
        "Parameter DetailType is not valid. Reason: DetailType can't have more than 128 characters.");

    private static readonly (string? Code, string? Message) DetailRefusal = ("MalformedDetail", "Detail is malformed.");

    /// <summary>
    /// Entries PutEvents refuses are refused again, code for code, when resubmitted unchanged, and
    /// once corrected are accepted under new EventIds; the consumer gets each event exactly by the
    /// EventId of the call that accepted it, and no refused version of an entry ever arrives.
    /// </summary>
    [Test]
    [DisplayName("events.put-events-failed-entries-resubmitted-unchanged-rejected-again-until-corrected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (bus, _) = await NewBus(ctx, "sim2real-resubmit-", TagValue);
        var source = FidelityContext.UniqueName("sim2real.resubmit.");
        var (rule, ruleArn) = await NewRule(ctx, bus, "sim2real-resubmit-r-", EventsEveryEventControl.SourceOnly(source), TagValue);
        var queue = await NewQueue(ctx, "sim2real-resubmit-q-", TagValue, goneCodes: QueueGoneCodes);
        await Point(ctx, bus, rule, ruleArn, queue, "q", "PutTargets failed");
        await EventsWarmUp.UntilRouted(ctx, bus, source, queue.Url);

        PutEventsRequestEntry Entry(string marker, string detailType = "ledger", string? detail = null) => new()
        {
            EventBusName = bus, Source = source, DetailType = detailType, Detail = detail ?? DetailOf(marker),
        };

        // The refused entries sit between accepted ones; m3's Detail is cut short of its closing brace.
        PutEventsRequestEntry[] batch =
        [
            Entry("m0"),
            Entry("m1", detailType: LongType),
            Entry("m2"),
            Entry("m3", detail: DetailOf("m3")[..^1]),
            Entry("m4"),
        ];
        var first = await Put(ctx, batch);
        var got = Outcomes(first);
        Ensure(got.Count == 5, $"{got.Count} result entries for 5 sent: {Repr(got)}");
        Ensure(TypeRefusal.Equals(got[1]) && DetailRefusal.Equals(got[3]), $"first call outcomes: {Repr(got)}");
        Ensure(
            new[] { 0, 2, 4 }.All(i => IsEventId(got[i] as string)),
            $"first call outcomes: {Repr(got)}, expected UUID EventIds at 0, 2 and 4");
        Ensure(first.FailedEntryCount == 2, $"FailedEntryCount {Repr(first.FailedEntryCount)} for {Repr(got)}");

        // The documented handler: resend exactly the entries that carry an ErrorCode, unchanged.
        var failed = batch.Zip(first.Entries).Where(x => x.Second.ErrorCode is not null).Select(x => x.First).ToArray();
        var again = await Put(ctx, failed);
        Ensure(
            Outcomes(again).SequenceEqual([TypeRefusal, DetailRefusal]),
            $"resubmitting the refused entries unchanged answered {Repr(Outcomes(again))}");
        Ensure(again.FailedEntryCount == 2, $"FailedEntryCount on the unchanged resubmit: {Repr(again.FailedEntryCount)}");

        var corrected = await Put(ctx, Entry("m1"), Entry("m3"));
        var redo = Outcomes(corrected);
        Ensure(
            corrected.FailedEntryCount == 0 && redo.All(x => IsEventId(x as string)),
            $"the corrected entries answered {Repr(redo)} with FailedEntryCount {Repr(corrected.FailedEntryCount)}");
        var expected = new Dictionary<string, string>
        {
            ["m0"] = (string)got[0]!, ["m1"] = (string)redo[0]!, ["m2"] = (string)got[2]!, ["m3"] = (string)redo[1]!, ["m4"] = (string)got[4]!,
        };
        Ensure(expected.Values.ToHashSet().Count == 5, $"EventIds are not distinct per event: {Repr(expected)}");

        var seen = new Dictionary<string, HashSet<string>>();
        var delivered = new List<JsonObject>();

        async Task Drain()
        {
            foreach (var ev in await Pull(ctx, queue.Url, 1))
            {
                if ((string?)ev["detail-type"] == EventsWarmUp.DetailType)
                {
                    continue;
                }

                delivered.Add(ev);
                var marker = (string?)ev["detail"]?["marker"] ?? "None";
                if (!seen.TryGetValue(marker, out var ids))
                {
                    seen[marker] = ids = [];
                }

                ids.Add((string?)ev["id"] ?? "None");
            }
        }

        var budget = Math.Max(20.0, Math.Min(DeliveryBudgetS, ctx.TimeLeftSeconds - 60.0));
        var start = FidelityTime.StartNew();
        while (!expected.Keys.All(seen.ContainsKey))
        {
            await Drain();
            if (start.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"after {EventsEveryEventControl.Whole(budget)}s only markers {Repr(Sorted(seen.Keys))} arrived");
            }
        }

        var latency = start.Elapsed.TotalSeconds;

        // A refused entry that was wrongly ingested would arrive late: hold the queue for 3x the delivery.
        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            await Drain();
        }

        var byMarker = seen.ToDictionary(kv => kv.Key, kv => Sorted(kv.Value));
        Ensure(
            byMarker.Count == expected.Count && byMarker.All(kv => expected.TryGetValue(kv.Key, out var id) && kv.Value.SequenceEqual([id])),
            $"delivered EventIds by marker {Repr(byMarker)}, expected {Repr(expected)}");
        var types = Sorted(delivered.Select(ev => (string?)ev["detail-type"] ?? "None").Distinct());
        Ensure(types.SequenceEqual(["ledger"]), $"delivered detail-types {Repr(types)}; a refused entry was ingested");
    }

    private static string DetailOf(string marker) => Dumps(new JsonObject { ["marker"] = marker });

    /// <summary>Per position: the EventId, or the (ErrorCode, ErrorMessage) pair of a refused entry.</summary>
    private static List<object?> Outcomes(PutEventsResponse result) =>
        [.. (result.Entries ?? []).Select(e => e.ErrorCode is not null ? (object?)(e.ErrorCode, e.ErrorMessage) : e.EventId)];
}
