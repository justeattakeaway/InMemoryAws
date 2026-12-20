using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.4's archive pattern checks share (each Python file carries its own copy of
/// <c>_wait_for</c>, <c>_drop_archive</c>, <c>_count_budget</c> and <c>_envelope</c>): TestEventPattern
/// grades every sample; then one archive per sample (the pattern narrowed to that sample's name)
/// and a pattern-less twin on the same bus take one event per sample, and once the twin counts
/// them all, each sample archive's <c>EventCount</c> says whether its event was kept.
/// </summary>
public static class EventsSampleArchives
{
    /// <summary>An archive's EventCount trails PutEvents by minutes.</summary>
    private const double CountBudgetS = 900;

    /// <summary>One sample: its name, the field's value (JSON) and whether the pattern holds for it.</summary>
    public sealed record Sample(string Name, string Value, bool Fits);

    /// <summary>
    /// What a check varies: its id, the name label (<c>sim2real-{Label}-</c>, the source
    /// <c>sim2real.{Label}.</c>), the letters naming the per-sample and twin archives, the detail
    /// field, detail-type and TestEventPattern envelope id, the pattern's <c>detail</c>, the samples,
    /// and the check's own failure wording.
    /// </summary>
    public sealed record Spec(
        string Check, string Label, string SampleLetter, string TwinLetter, string Field, string DetailType, string EventId, string Detail,
        IReadOnlyList<Sample> Samples, Wording Wording);

    /// <summary>The messages each check words its own way.</summary>
    /// <param name="Verdicts">(matched, keep) to the TestEventPattern mismatch.</param>
    /// <param name="Enabled">An archive name to what waiting for it to be ENABLED is called.</param>
    /// <param name="Twin">What the pattern-less archive is called ("unfiltered", "pattern-less").</param>
    /// <param name="Held">keep (repr) to what waiting for the sample archives is called.</param>
    /// <param name="Counts">(counts, expected) to the final mismatch.</param>
    public sealed record Wording(
        Func<List<string>, List<string>, string> Verdicts, Func<string, string> Enabled, string Twin, Func<string, string> Held,
        Func<Dictionary<string, long>, Dictionary<string, long>, string> Counts);

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName($"sim2real.{spec.Label}.");
        var pattern = new JsonObject { ["source"] = new JsonArray(source), ["detail"] = JsonNode.Parse(spec.Detail) };
        var keep = Sorted(spec.Samples.Where(s => s.Fits).Select(s => s.Name));

        var verdicts = new Dictionary<string, bool>();
        foreach (var s in spec.Samples)
        {
            verdicts[s.Name] = await Verdict(ctx, pattern, Envelope(ctx, spec, source, s));
        }

        var matched = Sorted(verdicts.Where(kv => kv.Value).Select(kv => kv.Key));
        Ensure(matched.SequenceEqual(keep), spec.Wording.Verdicts(matched, keep));

        var bus = FidelityContext.UniqueName($"sim2real-{spec.Label}-bus-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(spec.Check) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        // Each sample gets an archive of its own: the pattern narrowed to that sample's name, so the
        // archive's count tells whether that event alone was kept.
        var bySample = new Dictionary<string, string>();
        foreach (var s in spec.Samples)
        {
            var name = FidelityContext.UniqueName($"sim2real-{spec.Label}-{spec.SampleLetter}-");
            var narrowed = pattern.DeepClone().AsObject();
            narrowed["detail"]!["sample"] = new JsonArray(s.Name);
            await events.CreateArchiveAsync(new CreateArchiveRequest { ArchiveName = name, EventSourceArn = busArn, RetentionDays = 1, EventPattern = Dumps(narrowed) });
            ctx.OnCleanup(() => DropArchive(ctx, name));
            bySample[s.Name] = name;
        }

        var everything = FidelityContext.UniqueName($"sim2real-{spec.Label}-{spec.TwinLetter}-");
        await events.CreateArchiveAsync(new CreateArchiveRequest { ArchiveName = everything, EventSourceArn = busArn, RetentionDays = 1 });
        ctx.OnCleanup(() => DropArchive(ctx, everything));

        foreach (var name in bySample.Values.Append(everything))
        {
            var state = await WaitFor(
                async () => (await events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = name })).State?.Value,
                s => s == "ENABLED", 180, spec.Wording.Enabled(name));
            Ensure(state == "ENABLED", $"archive {name} is {Repr(state)}");
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. spec.Samples.Select(s => new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = spec.DetailType, Detail = Dumps(Detail(spec, s)) })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        // The archive without a pattern on the same bus is the twin that shows every event arrived.
        var total = spec.Samples.Count;
        var every = await WaitFor(
            async () => (await events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = everything })).EventCount ?? 0,
            n => n >= total, CountBudget(ctx, 300), $"the {spec.Wording.Twin} archive counting {total} events");
        Ensure(every == total, $"the {spec.Wording.Twin} archive counted {Repr(every)} events for {total} sent");

        async Task<Dictionary<string, long>> Held()
        {
            var counts = new Dictionary<string, long>();
            foreach (var (s, n) in bySample)
            {
                counts[s] = (await events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = n })).EventCount ?? 0;
            }

            return counts;
        }

        var want = spec.Samples.ToDictionary(s => s.Name, s => s.Fits ? 1L : 0L);
        await WaitFor(Held, c => keep.All(s => c[s] >= 1), CountBudget(ctx, 270), spec.Wording.Held(Repr(keep)));
        for (var i = 0; i < 3; i++)
        {
            var counts = await Held();
            Ensure(counts.Count == want.Count && counts.All(kv => want[kv.Key] == kv.Value), spec.Wording.Counts(counts, want));
            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }
    }

    private static JsonObject Detail(Spec spec, Sample s) => new() { ["sample"] = s.Name, [spec.Field] = JsonNode.Parse(s.Value) };

    private static JsonObject Envelope(FidelityContext ctx, Spec spec, string source, Sample s) => new()
    {
        ["id"] = spec.EventId,
        ["account"] = ctx.Account,
        ["source"] = source,
        ["time"] = "2026-01-01T00:00:00Z",
        ["region"] = ctx.Region,
        ["resources"] = new JsonArray(),
        ["detail-type"] = spec.DetailType,
        ["detail"] = Detail(spec, s),
    };

    /// <summary>Read until <paramref name="done"/> holds; raise naming the last value when the budget runs out.</summary>
    private static async Task<T> WaitFor<T>(Func<Task<T>> read, Func<T, bool> done, double budgetS, string what)
    {
        var started = FidelityTime.StartNew();
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (started.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"{what} did not happen within {budgetS.ToString("0", CultureInfo.InvariantCulture)}s; last read {Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Delete the archive and wait until it no longer describes, so its bus can go next.</summary>
    private static async Task DropArchive(FidelityContext ctx, string name)
    {
        var events = ctx.Events;
        var error = await FidelityContext.CaptureError(() => events.DeleteArchiveAsync(new DeleteArchiveRequest { ArchiveName = name }));
        if (error is not null && error.Code != NotFound)
        {
            throw error.Exception;
        }

        for (var i = 0; i < 60; i++)
        {
            error = await FidelityContext.CaptureError(() => events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = name }));
            if (error is not null)
            {
                if (error.Code == NotFound)
                {
                    return;
                }

                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"archive {name} still described two minutes after DeleteArchive");
    }

    /// <summary>The count wait: the declared bound, cut to what the runner still allows.</summary>
    private static double CountBudget(FidelityContext ctx, double reserveS) => Math.Min(CountBudgetS, ctx.TimeLeftSeconds - reserveS);
}
