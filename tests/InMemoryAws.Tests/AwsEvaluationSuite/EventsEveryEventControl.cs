using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.5's <c>events</c> operator checks share (each Python file carries its own copy of
/// <c>_probe</c>, <c>_own_queue</c>, <c>_wire_rule</c> and <c>_take</c>): TestEventPattern grades every
/// case; then a rule with the pattern and a source-only rule, each with a queue admitting only it, get
/// every case with no warm-up. The source-only rule receiving them all bounds how long the filtered
/// queue is held for a wrongly admitted event.
/// </summary>
public static class EventsEveryEventControl
{
    /// <summary>One case: its label, the detail TestEventPattern gets, the detail sent (both JSON text) and whether the pattern admits it.</summary>
    public sealed record Case(string Label, string ProbeDetail, string SentDetail, bool Admitted);

    /// <summary>
    /// What a check varies: its id, the name slug (<c>sim2real-{Slug}-</c>, and the source
    /// <c>sim2real.{Slug}.</c>), the detail-type, TestEventPattern's envelope id and time, the pattern's
    /// <c>detail</c>, the matcher as its verdict message names it, and the cases.
    /// </summary>
    public sealed record Spec(
        string Check, string Slug, string DetailType, string EventId, string Time, string Detail, string Matcher, IReadOnlyList<Case> Cases);

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var source = FidelityContext.UniqueName($"sim2real.{spec.Slug}.");
        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray(source), ["detail"] = JsonNode.Parse(spec.Detail) });

        var verdicts = new Dictionary<string, bool>();
        foreach (var c in spec.Cases)
        {
            verdicts[c.Label] = await Matches(ctx, pattern, Envelope(ctx, spec.EventId, source, spec.DetailType, spec.Time, c.ProbeDetail));
        }

        var expected = spec.Cases.ToDictionary(c => c.Label, c => c.Admitted);
        Ensure(SameVerdicts(verdicts, expected), $"TestEventPattern verdicts for {spec.Matcher}: got {Repr(verdicts)}, expected {Repr(expected)}");

        var (bus, _) = await NewBus(ctx, $"sim2real-{spec.Slug}-bus-", spec.Check);
        var filtered = await OwnQueue(ctx, spec.Check, spec.Slug, "filtered");
        var every = await OwnQueue(ctx, spec.Check, spec.Slug, "every");
        await WireRule(ctx, spec.Check, spec.Slug, bus, pattern, filtered);

        // The source-only rule receives every event sent: the delivery control.
        await WireRule(ctx, spec.Check, spec.Slug, bus, SourceOnly(source), every);

        await SendInTens(ctx, spec.Cases.Select(c => new PutEventsRequestEntry
        {
            EventBusName = bus, Source = source, DetailType = spec.DetailType, Detail = c.SentDetail,
        }));

        var labels = spec.Cases.Select(c => c.Label).ToHashSet();
        var admitted = spec.Cases.Where(c => c.Admitted).Select(c => c.Label).ToHashSet();
        var waitS = WaitSeconds(ctx);
        var began = FidelityTime.StartNew();
        var seenEvery = new HashSet<string>();
        var seenFiltered = new HashSet<string>();
        while (!(labels.IsSubsetOf(seenEvery) && admitted.IsSubsetOf(seenFiltered)))
        {
            if (began.Elapsed.TotalSeconds > waitS)
            {
                throw Fail(
                    $"after {Whole(waitS)} s the control queue lacked {Lacking(labels, seenEvery)} " +
                    $"and the filtered queue lacked {Lacking(admitted, seenFiltered)}");
            }

            seenEvery.UnionWith(await TakeLabels(ctx, every));
            seenFiltered.UnionWith(await TakeLabels(ctx, filtered));
        }

        var latency = began.Elapsed.TotalSeconds;

        // A wrongly admitted event would arrive within the control's latency; hold three times that.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            seenFiltered.UnionWith(await TakeLabels(ctx, filtered));
        }

        Ensure(seenFiltered.SetEquals(admitted), $"the rule delivered {Repr(Sorted(seenFiltered))}; expected exactly {Repr(Sorted(admitted))}");
    }

    /// <summary><c>_probe</c>: a complete event for TestEventPattern around <paramref name="detail"/>, whose text is kept as spelled.</summary>
    public static string Envelope(FidelityContext ctx, string id, string source, string detailType, string time, string detail)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var head = Dumps(new JsonObject
        {
            ["id"] = id,
            ["version"] = "0",
            ["account"] = ctx.Account,
            ["region"] = ctx.Region,
            ["source"] = source,
            ["detail-type"] = detailType,
            ["time"] = time,
            ["resources"] = new JsonArray(),
        });
        return head[..^1] + ", \"detail\": " + detail + "}";
    }

    /// <summary>TestEventPattern's <c>Result</c>.</summary>
    public static async Task<bool> Matches(FidelityContext ctx, string pattern, string @event)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (await ctx.Events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = @event })).Result
            ?? throw new KeyNotFoundException("Result");
    }

    /// <summary>Whether two label-to-verdict tables are equal.</summary>
    public static bool SameVerdicts(Dictionary<string, bool> got, Dictionary<string, bool> want)
    {
        ArgumentNullException.ThrowIfNull(got);
        ArgumentNullException.ThrowIfNull(want);
        return got.Count == want.Count && got.All(kv => want.TryGetValue(kv.Key, out var w) && w == kv.Value);
    }

    /// <summary><c>json.dumps({"source": [source]})</c>.</summary>
    public static string SourceOnly(string source) => Dumps(new JsonObject { ["source"] = new JsonArray(source) });

    /// <summary><c>_own_queue</c>: a queue <c>sim2real-{slug}-{label}-</c>.</summary>
    public static Task<Queue> OwnQueue(FidelityContext ctx, string check, string slug, string label) =>
        NewQueue(ctx, $"sim2real-{slug}-{label}-", check, goneCodes: QueueGoneCodes);

    /// <summary><c>_wire_rule</c>: a rule on <paramref name="bus"/> forwarding what the pattern matches to the queue, the queue's only sender.</summary>
    public static async Task WireRule(FidelityContext ctx, string check, string slug, string bus, string pattern, Queue queue)
    {
        var (name, arn) = await NewRule(ctx, bus, $"sim2real-{slug}-rule-", pattern, check);
        await Point(ctx, bus, name, arn, queue, "q", "PutTargets left entries out");
    }

    /// <summary>PutEvents in requests of up to ten entries, none of which may be refused.</summary>
    public static async Task SendInTens(FidelityContext ctx, IEnumerable<PutEventsRequestEntry> entries)
    {
        foreach (var batch in entries.Chunk(10))
        {
            var sent = await Put(ctx, batch);
            Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");
        }
    }

    /// <summary><c>_take</c>: labels of the events one receive returns; each message is deleted once read.</summary>
    public static async Task<IEnumerable<string>> TakeLabels(FidelityContext ctx, Queue queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        return (await Pull(ctx, queue.Url, 1)).Select(e => DetailText(e, "label"));
    }

    /// <summary><c>max(30.0, min(180.0, time_left() - 60.0))</c>.</summary>
    public static double WaitSeconds(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 60.0));
    }

    /// <summary><c>{sorted(want - seen)!r}</c>.</summary>
    public static string Lacking(IEnumerable<string> want, IEnumerable<string> seen) => Repr(Sorted(want.Except(seen)));

    /// <summary><c>{seconds:.0f}</c>.</summary>
    public static string Whole(double seconds) => Math.Round(seconds, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture);
}
