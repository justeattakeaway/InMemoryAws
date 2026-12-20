using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.4's <c>events</c> checks with a <c>_CASES</c> table of detail fields share (each
/// Python file carries its own copy of <c>_test_envelope</c>, <c>_sink</c>, <c>_route</c> and
/// <c>_markers</c>): TestEventPattern grades every case first; then a pattern rule and a source-only
/// twin, each with a queue admitting only its rule, take one event per case (each carrying a unique
/// marker), the twin must deliver all of them, and the pattern rule exactly the matching ones, held
/// for <c>max(10, 3 x latency)</c>.
/// </summary>
public static class EventsMarkedCasesBesideTwin
{
    /// <summary>One case: its label, the detail fields beside the marker (a JSON object) and whether the pattern matches.</summary>
    public sealed record Case(string Label, string Fields, bool Want);

    /// <summary>
    /// What a check varies: its id, the name label (<c>sim2real-{Label}-</c>, and the source
    /// <c>sim2real.{Label}.</c>), the detail-type, the operand (as the failure message prints it),
    /// the pattern's <c>detail</c> and the cases.
    /// </summary>
    public sealed record Spec(string Check, string Label, string DetailType, string Operand, string Detail, IReadOnlyList<Case> Cases);

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName($"sim2real.{spec.Label}.");
        var pattern = new JsonObject { ["source"] = new JsonArray(source), ["detail"] = JsonNode.Parse(spec.Detail) };

        foreach (var (label, fields, want) in spec.Cases)
        {
            var got = (await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = TestEnvelope(ctx, spec, source, fields),
            })).Result;
            Ensure(
                got == want,
                $"TestEventPattern of {Repr(JsonNode.Parse(spec.Operand))} on {label} {Repr(JsonNode.Parse(fields))}: expected {Repr(want)}, got {Repr(got)}");
        }

        var bus = FidelityContext.UniqueName($"sim2real-{spec.Label}-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(spec.Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var (matchedUrl, matchedArn) = await Sink(ctx, spec, "match");
        var (everyUrl, everyArn) = await Sink(ctx, spec, "every");
        await Route(ctx, spec, bus, pattern, matchedUrl, matchedArn);

        // The twin names only the source, so it receives every event the check sends.
        await Route(ctx, spec, bus, new JsonObject { ["source"] = new JsonArray(source) }, everyUrl, everyArn);

        var markerOf = spec.Cases.ToDictionary(c => c.Label, c => FidelityContext.UniqueName($"{c.Label}-"));
        var entries = spec.Cases.Select(c =>
        {
            var detail = Parse(c.Fields);
            detail["marker"] = markerOf[c.Label];
            return new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = spec.DetailType, Detail = Dumps(detail) };
        }).ToList();
        for (var start = 0; start < entries.Count; start += 10)
        {
            var sent = await events.PutEventsAsync(new PutEventsRequest { Entries = entries.GetRange(start, Math.Min(10, entries.Count - start)) });
            Ensure(sent.FailedEntryCount == 0, $"PutEvents refused an entry: {EntriesRepr(sent)}");
        }

        var sentAll = markerOf.Values.ToHashSet();
        var wantMatched = spec.Cases.Where(c => c.Want).Select(c => markerOf[c.Label]).ToHashSet();
        var everything = new HashSet<string>();
        var matched = new HashSet<string>();
        var began = FidelityTime.StartNew();
        while (!(sentAll.IsSubsetOf(everything) && wantMatched.IsSubsetOf(matched)))
        {
            Ensure(
                began.Elapsed.TotalSeconds < 150,
                $"after 150 s the source-only rule had delivered {everything.Intersect(sentAll).Count()} of " +
                $"{sentAll.Count} events and the pattern rule {matched.Intersect(wantMatched).Count()} of " +
                $"{wantMatched.Count}; missing from the pattern rule: " +
                $"{Repr(Sorted(markerOf.Where(kv => wantMatched.Contains(kv.Value) && !matched.Contains(kv.Value)).Select(kv => kv.Key)))}");
            everything.UnionWith(await Markers(ctx, everyUrl));
            matched.UnionWith(await Markers(ctx, matchedUrl));
        }

        var latency = began.Elapsed.TotalSeconds;

        // A wrongly matched event lands within the latency the twin showed; hold three times that.
        var hold = FidelityTime.StartNew();
        var holdFor = Math.Max(10.0, 3.0 * latency);
        while (hold.Elapsed.TotalSeconds < holdFor)
        {
            matched.UnionWith(await Markers(ctx, matchedUrl));
        }

        var wrong = Sorted(markerOf.Where(kv => matched.Contains(kv.Value) && !wantMatched.Contains(kv.Value)).Select(kv => kv.Key));
        Ensure(wrong.Count == 0, $"the pattern rule delivered events its pattern does not match: {Repr(wrong)}");
        Ensure(matched.SetEquals(wantMatched), $"the pattern rule delivered {matched.Count} events, expected {wantMatched.Count}");
    }

    /// <summary>An event carrying every field TestEventPattern requires, with <paramref name="fields"/> as its detail.</summary>
    private static string TestEnvelope(FidelityContext ctx, Spec spec, string source, string fields) => Dumps(new JsonObject
    {
        ["version"] = "0",
        ["id"] = "3f1c9a52-7d0e-4b8a-9c61-2e5d4f7a8b90",
        ["detail-type"] = spec.DetailType,
        ["source"] = source,
        ["account"] = ctx.Account,
        ["region"] = ctx.Region,
        ["time"] = "2026-02-03T04:05:06Z",
        ["resources"] = new JsonArray(),
        ["detail"] = JsonNode.Parse(fields),
    });

    /// <summary>A queue of the check's own; returns its URL and ARN.</summary>
    private static async Task<(string Url, string Arn)> Sink(FidelityContext ctx, Spec spec, string role)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName($"sim2real-{spec.Label}-{role}-"),
            Tags = new() { ["sim2real"] = spec.Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>A rule on <paramref name="bus"/> sending what <paramref name="pattern"/> matches to the queue, which admits only it.</summary>
    private static async Task Route(FidelityContext ctx, Spec spec, string bus, JsonObject pattern, string url, string queueArn)
    {
        var events = ctx.Events;
        var rule = FidelityContext.UniqueName($"sim2real-{spec.Label}-rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(pattern),
            State = RuleState.ENABLED,
            Tags = Tags(spec.Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "sink", Arn = queueArn }] });
        Ensure(added.FailedEntryCount == 0, $"PutTargets refused the queue: {FailedTargets(added)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["sink"] }), NotFound));
    }

    /// <summary>The markers of the events one receive returns; a redelivered copy adds nothing new.</summary>
    private static async Task<HashSet<string>> Markers(FidelityContext ctx, string url)
    {
        var got = await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        return [.. (got.Messages ?? []).Select(m => JsonNode.Parse(m.Body)!["detail"]!["marker"]!.GetValue<string>())];
    }
}
