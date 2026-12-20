using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape three v1.0.4 <c>events</c> checks share (each Python file carries its own copy of
/// <c>_event_json</c>, <c>_sink</c>, <c>_route</c>, <c>_probes</c> and <c>_send</c>): TestEventPattern
/// grades every case; then a filtered rule and a source-only catch-all, each with a queue (visibility
/// timeout 600, so a delivery is read once) admitting only its rule, are warmed with a matching event
/// until both delivered one; every case then rides one PutEvents, each carrying a unique probe marker,
/// and after a hold of three times the delivery latency the filtered rule must have delivered exactly
/// the matching cases and the catch-all every one.
/// </summary>
public static class EventsFilteredBesideCatchAll
{
    /// <summary>
    /// One case: its label, its detail (a JSON object, without the probe marker), whether the pattern
    /// matches it, and how the TestEventPattern failure names it (<c>"TestEventPattern for {Describe}: ..."</c>).
    /// </summary>
    public sealed record Case(string Label, string Detail, bool Want, string Describe);

    /// <summary>
    /// What a check varies: its id, the name label (<c>sim2real-{Label}-</c>, and the source
    /// <c>sim2real.{Label}.</c>), the detail-type, the envelope id TestEventPattern gets, the pattern's
    /// <c>detail</c>, the cases, the warm-up detail and what the warm-up failure calls it, whether the
    /// hold is three times the first arrival's latency (bounded to 60 s) rather than the whole
    /// batch's, the rule's description in the final mismatch, and (when set) a detail field whose
    /// catch-all copy must carry each case's code points unchanged.
    /// </summary>
    public sealed record Spec(
        string Check, string Label, string DetailType, string EventId, string Detail, IReadOnlyList<Case> Cases,
        string Warm, string WarmNoun, bool FirstArrivalLatency, string Noun, string? UnchangedField = null);

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName($"sim2real.{spec.Label}.");
        var pattern = new JsonObject { ["source"] = new JsonArray(source), ["detail"] = JsonNode.Parse(spec.Detail) };

        foreach (var c in spec.Cases)
        {
            var verdict = (await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = EventJson(ctx, spec, source, Parse(c.Detail)),
            })).Result;
            Ensure(verdict == c.Want, $"TestEventPattern for {c.Describe}: expected {Repr(c.Want)}, got {Repr(verdict)}");
        }

        var bus = FidelityContext.UniqueName($"sim2real-{spec.Label}-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(spec.Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var (keptUrl, keptArn) = await Sink(ctx, spec, "kept");
        var (allUrl, allArn) = await Sink(ctx, spec, "all");
        await Route(ctx, spec, bus, pattern, keptUrl, keptArn, "filtered");
        await Route(ctx, spec, bus, new JsonObject { ["source"] = new JsonArray(source) }, allUrl, allArn, "catchall");

        // A new rule may take a moment to take effect: resend a matching event until both rules
        // have delivered one, so every later event meets two live rules.
        var readyKept = new Dictionary<string, JsonObject>();
        var readyAll = new Dictionary<string, JsonObject>();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Send(ctx, spec, bus, source, [WithProbe(spec.Warm, $"ready-{attempt}")]);
            for (var i = 0; i < 3; i++)
            {
                await Probes(ctx, keptUrl, readyKept);
                await Probes(ctx, allUrl, readyAll);
                if (readyKept.Count > 0 && readyAll.Count > 0)
                {
                    break;
                }
            }

            if (readyKept.Count > 0 && readyAll.Count > 0)
            {
                break;
            }
        }

        Ensure(
            readyKept.Count > 0 && readyAll.Count > 0,
            $"the {spec.WarmNoun} never reached both rules: filtered {Repr(Sorted(readyKept.Keys))}, catch-all {Repr(Sorted(readyAll.Keys))}");

        var markers = spec.Cases.ToDictionary(c => c.Label, c => FidelityContext.UniqueName($"{c.Label}-"));
        await Send(ctx, spec, bus, source, [.. spec.Cases.Select(c => WithProbe(c.Detail, markers[c.Label]))]);
        var everything = markers.Values.ToHashSet();
        var expected = spec.Cases.Where(c => c.Want).Select(c => markers[c.Label]).ToHashSet();

        var kept = new Dictionary<string, JsonObject>();
        var seen = new Dictionary<string, JsonObject>();
        var start = FidelityTime.StartNew();
        double? latency = null; // time until the first of the batch's events arrived: one event's latency
        while (!(everything.IsSubsetOf(seen.Keys) && expected.IsSubsetOf(kept.Keys)))
        {
            Ensure(
                start.Elapsed.TotalSeconds < 120,
                $"in 120 s the catch-all rule delivered {seen.Keys.Intersect(everything).Count()} of {everything.Count} " +
                $"events and the filtered rule {kept.Keys.Intersect(expected).Count()} of {expected.Count}");
            await Probes(ctx, keptUrl, kept);
            await Probes(ctx, allUrl, seen);
            if (latency is null && seen.Keys.Concat(kept.Keys).Any(everything.Contains))
            {
                latency = start.Elapsed.TotalSeconds;
            }
        }

        // Keep reading for three times the delivery latency so a late wrong delivery is caught.
        var holdFor = spec.FirstArrivalLatency
            ? Math.Min(60.0, Math.Max(10.0, 3.0 * (latency ?? start.Elapsed.TotalSeconds)))
            : Math.Max(10.0, 3.0 * start.Elapsed.TotalSeconds);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < holdFor)
        {
            await Probes(ctx, keptUrl, kept);
            await Probes(ctx, allUrl, seen);
        }

        var byMarker = markers.ToDictionary(kv => kv.Value, kv => kv.Key);
        Ensure(
            kept.Keys.Where(everything.Contains).ToHashSet().SetEquals(expected),
            $"the {spec.Noun} rule delivered {Repr(Sorted(kept.Keys.Where(byMarker.ContainsKey).Select(m => byMarker[m])))}; " +
            $"expected only {Repr(Sorted(spec.Cases.Where(c => c.Want).Select(c => c.Label)))}");
        Ensure(
            everything.IsSubsetOf(seen.Keys),
            $"the catch-all rule delivered {Repr(Sorted(seen.Keys.Where(byMarker.ContainsKey).Select(m => byMarker[m])))}");

        if (spec.UnchangedField is { } field)
        {
            // Delivery carries each value's code points unchanged, so the withheld one was not rewritten.
            foreach (var c in spec.Cases)
            {
                var got = seen[markers[c.Label]][field]!.GetValue<string>();
                var value = Parse(c.Detail)[field]!.GetValue<string>();
                Ensure(got == value, $"the catch-all copy of {c.Label} carried {CodePoints(got)}, sent {CodePoints(value)}");
            }
        }
    }

    /// <summary><c>[hex(ord(c)) for c in value]</c>, as Python prints the list.</summary>
    public static string CodePoints(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var points = new List<string>();
        for (var i = 0; i < value.Length; i += char.IsSurrogatePair(value, i) ? 2 : 1)
        {
            points.Add("0x" + char.ConvertToUtf32(value, i).ToString("x", CultureInfo.InvariantCulture));
        }

        return Repr(points);
    }

    private static string WithProbe(string detail, string probe)
    {
        var d = Parse(detail);
        d["probe"] = probe;
        return Dumps(d);
    }

    /// <summary>A complete event envelope, with every field TestEventPattern requires.</summary>
    private static string EventJson(FidelityContext ctx, Spec spec, string source, JsonObject detail) => Dumps(new JsonObject
    {
        ["id"] = spec.EventId,
        ["version"] = "0",
        ["source"] = source,
        ["detail-type"] = spec.DetailType,
        ["account"] = ctx.Account,
        ["region"] = ctx.Region,
        ["time"] = "2026-01-02T03:04:05Z",
        ["resources"] = new JsonArray(),
        ["detail"] = detail,
    });

    /// <summary>A queue that keeps a read message hidden, so each delivery is read once.</summary>
    private static async Task<(string Url, string Arn)> Sink(FidelityContext ctx, Spec spec, string label)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName($"sim2real-{spec.Label}-{label}-"),
            Attributes = new() { ["VisibilityTimeout"] = "600" },
            Tags = new() { ["sim2real"] = spec.Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>A rule on <paramref name="bus"/> with <paramref name="pattern"/> delivering to the queue, which admits only that rule.</summary>
    private static async Task Route(FidelityContext ctx, Spec spec, string bus, JsonObject pattern, string url, string queueArn, string label)
    {
        var events = ctx.Events;
        var name = FidelityContext.UniqueName($"sim2real-{spec.Label}-{label}-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = name,
            EventBusName = bus,
            EventPattern = Dumps(pattern),
            State = RuleState.ENABLED,
            Tags = Tags(spec.Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = name, EventBusName = bus, Targets = [new Target { Id = "sink", Arn = queueArn }] });
        Ensure(added.FailedEntryCount == 0, $"PutTargets refused the queue: {FailedTargets(added)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = ["sink"] }), NotFound));
    }

    /// <summary>The probe markers (with their details) of the events one short poll of <paramref name="url"/> returns.</summary>
    private static async Task Probes(FidelityContext ctx, string url, Dictionary<string, JsonObject> into)
    {
        var got = await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        foreach (var m in got.Messages ?? [])
        {
            var detail = JsonNode.Parse(m.Body)!["detail"]!.AsObject();
            into[detail["probe"]!.GetValue<string>()] = detail;
        }
    }

    private static async Task Send(FidelityContext ctx, Spec spec, string bus, string source, List<string> details)
    {
        var sent = await ctx.Events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. details.Select(d => new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = spec.DetailType, Detail = d })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused an entry: {EntriesRepr(sent)}");
    }
}
