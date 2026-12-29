// Translated from behavioral/events/check_default_bus_takes_put_events_by_omitted_name_by_name_and_by_arn.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.default-bus-takes-put-events-by-omitted-name-by-name-and-by-arn</summary>
[Category("AwsEvaluationSuite")]
public sealed class DefaultBusTakesPutEventsByOmittedNameByNameAndByArn
{
    private const string TagValue = "default-bus-addressing";
    private const double DeliveryBudgetS = 150.0;

    /// <summary>
    /// PutEvents entries that omit EventBusName, name "default" or give the default bus ARN all
    /// land on the default bus and reach its rule under their own EventIds, while a custom bus rule
    /// with the same pattern receives only the entry addressed to that bus.
    /// </summary>
    [Test]
    [DisplayName("events.default-bus-takes-put-events-by-omitted-name-by-name-and-by-arn")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var defaultBus = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = "default" });
        Ensure(defaultBus.Name == "default", $"DescribeEventBus(default) named {Repr(defaultBus.Name)}");
        var defaultArn = defaultBus.Arn;
        Ensure(
            Regex.IsMatch(defaultArn, $@"\Aarn:[^:]+:events:{Regex.Escape(ctx.Region)}:{ctx.Account}:event-bus/default\z"),
            $"default bus ARN has the shape {Repr(defaultArn)}");

        var (custom, _) = await NewBus(ctx, "sim2real-defbus-", TagValue);

        var source = FidelityContext.UniqueName("sim2real.defbus.");
        var defaultUrl = await RuleToQueue(ctx, "default", source);
        var customUrl = await RuleToQueue(ctx, custom, source);
        await EventsWarmUp.UntilRouted(ctx, "default", source, defaultUrl);
        await EventsWarmUp.UntilRouted(ctx, custom, source, customUrl);

        string[] labels = ["omitted", "by-name", "by-arn", "custom"];
        PutEventsRequestEntry Entry(string label, string? bus) => new()
        {
            Source = source, DetailType = "addressing", Detail = Dumps(new JsonObject { ["label"] = label }), EventBusName = bus,
        };
        var sent = await Put(ctx, Entry(labels[0], null), Entry(labels[1], "default"), Entry(labels[2], defaultArn), Entry(labels[3], custom));
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EventsFidelity.EntriesRepr(sent)}");
        Ensure(sent.Entries.Count == labels.Length, $"{sent.Entries.Count} result entries for 4 sent");
        var ids = labels.Zip(sent.Entries).ToDictionary(x => x.First, x => x.Second.EventId);
        Ensure(ids.Values.All(IsEventId), $"EventIds by entry: {Repr(ids)}, expected UUIDs");
        Ensure(ids.Values.ToHashSet().Count == 4, $"EventIds by entry: {Repr(ids)}");

        HashSet<string?> wantDefault = ["omitted", "by-name", "by-arn"];
        HashSet<string?> wantCustom = ["custom"];
        var onDefault = new List<JsonObject>();
        var onCustom = new List<JsonObject>();

        var budget = Math.Max(20.0, Math.Min(DeliveryBudgetS, ctx.TimeLeftSeconds - 60.0));
        var start = FidelityTime.StartNew();
        while (!(wantDefault.IsSubsetOf(LabelsOf(onDefault)) && wantCustom.IsSubsetOf(LabelsOf(onCustom))))
        {
            onDefault.AddRange(await Drain(ctx, defaultUrl));
            onCustom.AddRange(await Drain(ctx, customUrl));
            if (start.Elapsed.TotalSeconds > budget)
            {
                throw Fail(
                    $"after {EventsEveryEventControl.Whole(budget)}s the default rule saw {Seen(onDefault)} " +
                    $"and the custom rule {Seen(onCustom)}");
            }
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold both queues for a window sized from the measured delivery, so a stray entry shows up.
        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            onDefault.AddRange(await Drain(ctx, defaultUrl));
            onCustom.AddRange(await Drain(ctx, customUrl));
        }

        Ensure(
            wantDefault.SetEquals(LabelsOf(onDefault)),
            $"the default bus rule received {Seen(onDefault)}, expected {Repr(Sorted(wantDefault!))}");
        Ensure(wantCustom.SetEquals(LabelsOf(onCustom)), $"the custom bus rule received {Seen(onCustom)}, expected ['custom']");
        foreach (var ev in onDefault.Concat(onCustom))
        {
            var label = DetailText(ev, "label");
            Ensure((string?)ev["id"] == ids[label], $"event {Repr(label)} arrived as id {Repr(ev["id"])}, PutEvents gave {Repr(ids[label])}");
            Ensure(
                (string?)ev["source"] == source && (string?)ev["detail-type"] == "addressing",
                $"event {Repr(label)} arrived with source {Repr(ev["source"])} and detail-type {Repr(ev["detail-type"])}");
            Ensure(
                (string?)ev["account"] == ctx.Account && (string?)ev["region"] == ctx.Region,
                $"event {Repr(label)} arrived for account shape {((string?)ev["account"])?.Length} digits, region {Repr(ev["region"])}");
        }
    }

    private static IEnumerable<string?> LabelsOf(IEnumerable<JsonObject> envelopes) => envelopes.Select(e => (string?)e["detail"]?["label"]);

    /// <summary><c>{sorted(map(str, labels_of(evs)))}</c>.</summary>
    private static string Seen(IEnumerable<JsonObject> envelopes) => Repr(Sorted(LabelsOf(envelopes).Select(l => l ?? "None").Distinct()));

    /// <summary>A rule on <paramref name="bus"/> matching <paramref name="source"/>, targeting a queue of its own; returns the queue URL.</summary>
    private static async Task<string> RuleToQueue(FidelityContext ctx, string bus, string source)
    {
        var (name, arn) = await NewRule(ctx, bus, "sim2real-defbus-r-", EventsEveryEventControl.SourceOnly(source), TagValue);
        var queue = await NewQueue(ctx, "sim2real-defbus-q-", TagValue, goneCodes: QueueGoneCodes);
        await Point(ctx, bus, name, arn, queue, "q", $"PutTargets on {Repr(bus)} failed");
        return queue.Url;
    }

    /// <summary>Every non-warm-up event envelope one receive returns, each message deleted once read.</summary>
    private static async Task<IEnumerable<JsonObject>> Drain(FidelityContext ctx, string url) =>
        (await Pull(ctx, url, 1)).Where(e => (string?)e["detail-type"] != EventsWarmUp.DetailType);
}
