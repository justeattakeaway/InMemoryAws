// Translated from behavioral/events/check_put_events_detail_integer_one_past_int64_range_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-detail-integer-one-past-int64-range-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsDetailIntegerOnePastInt64RangeRejected
{
    private const string Check = "put-events-detail-integer-one-past-int64-range-rejected";
    private const decimal Int64Max = long.MaxValue;
    private const decimal Int64Min = long.MinValue;
    private const string DetailType = "LedgerTotal";

    private static readonly (string Slot, decimal Value)[] Values =
    [
        ("max", Int64Max), ("over_max", Int64Max + 1),
        ("min", Int64Min), ("under_min", Int64Min - 1),
    ];

    /// <summary>
    /// PutEvents takes Detail integers from -2^63 to 2^63-1: in one batch the two bounds are
    /// accepted and delivered exact, while one past either bound fails only that entry as
    /// MalformedDetail and reaches no target.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/APIReference/API_PutEvents.html
    /// </summary>
    [Test]
    [DisplayName("events.put-events-detail-integer-one-past-int64-range-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var source = FidelityContext.UniqueName("sim2real.int64.");
        var (bus, _) = await NewBus(ctx, "sim2real-int64-bus-", Check);
        var queue = await NewQueue(ctx, "sim2real-int64-q-", Check);
        var (rule, ruleArn) = await NewRule(ctx, bus, "sim2real-int64-rule-", EventsEveryEventControl.SourceOnly(source), Check);
        await Point(ctx, bus, rule, ruleArn, queue, "ledger", refused: null);

        PutEventsRequestEntry Entry(string slot, decimal total) => new()
        {
            EventBusName = bus,
            Source = source,
            DetailType = DetailType,
            Detail = $$"""{"slot": "{{slot}}", "total": {{Digits(total)}}}""",
        };
        PutEventsRequestEntry[] entries = [.. Values.Select(v => Entry(v.Slot, v.Value))];
        var resp = await Put(ctx, entries);
        var results = resp.Entries;
        Ensure(results.Count == entries.Length, $"{results.Count} results for {entries.Length} entries: {EventsFidelity.EntriesRepr(resp)}");
        Ensure(resp.FailedEntryCount == 2, $"FailedEntryCount {Repr(resp.FailedEntryCount)}: {EventsFidelity.EntriesRepr(resp)}");
        foreach (var index in new[] { 1, 3 })
        {
            Ensure(
                (results[index].ErrorCode, results[index].ErrorMessage) == ("MalformedDetail", "Detail is malformed."),
                $"{Values[index].Slot} entry, {Digits(Values[index].Value)}, answered {EntryText(results[index])}");
            Ensure(results[index].EventId is null, $"refused entry carries an id: {EntryText(results[index])}");
        }

        var accepted = new Dictionary<string, (string Slot, decimal Value)>();
        foreach (var index in new[] { 0, 2 })
        {
            Ensure(
                IsEventId(results[index].EventId) && results[index].ErrorCode is null,
                $"{Values[index].Slot} entry, {Digits(Values[index].Value)}, was not accepted with a UUID id: {EntryText(results[index])}");
            accepted[results[index].EventId] = Values[index];
        }

        Ensure(accepted.Count == 2, $"the two accepted entries share an id: {EventsFidelity.EntriesRepr(resp)}");

        var deadline = Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds - 60));
        var clock = FidelityTime.StartNew();
        var seen = new Dictionary<string, JsonObject>();
        async Task Drain()
        {
            foreach (var env in await Pull(ctx, queue.Url, 2))
            {
                seen[env["id"]!.GetValue<string>()] = env;
            }
        }

        while (!accepted.Keys.All(seen.ContainsKey))
        {
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"accepted ids {Repr(Sorted(accepted.Keys))} not all delivered; saw {Repr(seen)}");
            }

            await Drain();
        }

        // A later event on the same rule and target bounds the wait for any refused entry's delivery.
        var marker = await Put(ctx, Entry("marker", 0));
        Ensure(marker.FailedEntryCount == 0, $"the marker entry was refused: {EventsFidelity.EntriesRepr(marker)}");
        var markerId = marker.Entries[0].EventId;
        Ensure(IsEventId(markerId) && !accepted.ContainsKey(markerId), $"marker EventId shape: {EventsFidelity.EntriesRepr(marker)}");
        while (!seen.ContainsKey(markerId))
        {
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"the marker event never arrived; saw {Repr(Sorted(seen.Keys))}");
            }

            await Drain();
        }

        foreach (var (eventId, (slot, value)) in accepted)
        {
            var detail = seen[eventId]["detail"];
            Ensure(
                detail is JsonObject { Count: 2 } d && (string?)d["slot"] == slot && ExactNumber(d["total"]) == value,
                $"{slot} event delivered detail {Repr(detail)}, sent total {Digits(value)}");
        }

        var strays = seen.Where(kv => !accepted.ContainsKey(kv.Key) && kv.Key != markerId).Select(kv => kv.Value).ToList();
        Ensure(strays.Count == 0, $"events other than the accepted ones arrived: {Repr(strays)}");

        var resent = await Put(ctx, entries[0], entries[2]);
        Ensure(resent.FailedEntryCount == 0, $"the in-range entries resent alone: {EventsFidelity.EntriesRepr(resent)}");
    }

    private static string Digits(decimal value) => value.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>A delivered number's exact value, however it is spelled.</summary>
    private static decimal? ExactNumber(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            ? decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture)
            : null;
}
