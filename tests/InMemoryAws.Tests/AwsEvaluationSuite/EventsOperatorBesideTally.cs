using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.4's <c>events__sqs</c> operator checks share (each Python file carries its own copy
/// of <c>_own_queue</c>, <c>_route</c>, <c>_collect</c> and <c>_entry</c>): a match-all "tally" rule
/// and an operator rule, each with a queue admitting only its rule. TestEventPattern grades every
/// case; a primer both rules match proves the operator rule's wiring and measures its latency; then
/// every case rides one PutEvents, the tally must deliver all of them, the operator queue is held for
/// <c>max(10, 3 x latency)</c> and must hold exactly the matching cases, unaltered.
/// </summary>
public static class EventsOperatorBesideTally
{
    /// <summary>One case: its name, the value (JSON) and whether the rule delivers it.</summary>
    public sealed record Case(string Name, string Value, bool Want);

    /// <summary>
    /// What a check varies: its id, the name label (<c>sim2real-xsvc-{Label}-</c>), the source prefix,
    /// the detail-type, the field the value goes in, the matcher (the pattern beside source and
    /// detail-type), the primer's value, the cases and the rule's description in the final mismatch.
    /// With <paramref name="Field"/> <see langword="null"/>, each value is a list of table paths that
    /// become DynamoDB table ARNs in the event's <c>resources</c>, and the detail holds only the case.
    /// </summary>
    public sealed record Spec(
        string Check, string Label, string SourcePrefix, string Kind, string? Field, string Matcher, string Primer, IReadOnlyList<Case> Cases, string Noun);

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName($"sim2real-xsvc-{spec.Label}-");
        var source = FidelityContext.UniqueName(spec.SourcePrefix);

        var (tallyUrl, tallyArn) = await OwnQueue(ctx, spec, $"{spec.Label}-all");
        var (probeUrl, probeArn) = await OwnQueue(ctx, spec, $"{spec.Label}-hit");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(spec.Check) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var partition = busArn.Split(':')[1];
        var tablePrefix = $"arn:{partition}:dynamodb:{ctx.Region}:{ctx.Account}:table/";
        var sentResources = spec.Cases.ToDictionary(c => c.Name, c => Arns(tablePrefix, c.Value));

        var probePattern = new JsonObject { ["source"] = new JsonArray(source), ["detail-type"] = new JsonArray(spec.Kind) };
        foreach (var (key, value) in Parse(spec.Matcher))
        {
            probePattern[key] = value?.DeepClone();
        }

        await Route(ctx, spec, bus, $"{bus}-all", new JsonObject { ["source"] = new JsonArray(source) }, tallyUrl, tallyArn);
        await Route(ctx, spec, bus, $"{bus}-hit", probePattern, probeUrl, probeArn);

        var verdicts = new Dictionary<string, object?>();
        foreach (var c in spec.Cases)
        {
            var envelope = new JsonObject
            {
                ["version"] = "0",
                ["id"] = "0d9c2a7e-4b1f-4e55-9a31-5c8e2f7a1b20",
                ["detail-type"] = spec.Kind,
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2026-03-01T12:00:00Z",
                ["region"] = ctx.Region,
                ["resources"] = spec.Field is null ? ToArray(sentResources[c.Name]) : new JsonArray(),
                ["detail"] = Detail(spec, c.Name, c.Value),
            };
            verdicts[c.Name] = (await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(probePattern), Event = Dumps(envelope) })).Result;
        }

        var wanted = spec.Cases.Where(c => c.Want).Select(c => c.Name).ToHashSet();
        Ensure(spec.Cases.All(c => verdicts[c.Name] is bool b && b == wanted.Contains(c.Name)), $"TestEventPattern verdicts were {Repr(verdicts)}");

        // A primer both rules match proves the operator rule's own wiring and measures its latency.
        var probe = new Dictionary<string, JsonObject>();
        var tally = new Dictionary<string, JsonObject>();
        var started = FidelityTime.StartNew();
        var sent = await events.PutEventsAsync(new PutEventsRequest { Entries = [Entry(spec, bus, source, "primer", spec.Primer, tablePrefix)] });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused the primer: {EntriesRepr(sent)}");
        var limit = WaitS(ctx, 150);
        while (!probe.ContainsKey("primer"))
        {
            Ensure(started.Elapsed.TotalSeconds < limit, $"the primer never reached the operator rule's queue: {Repr(probe)}");
            await Collect(ctx, probeUrl, probe);
        }

        var latency = started.Elapsed.TotalSeconds;

        sent = await events.PutEventsAsync(new PutEventsRequest { Entries = [.. spec.Cases.Select(c => Entry(spec, bus, source, c.Name, c.Value, tablePrefix))] });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");
        var waiting = FidelityTime.StartNew();
        limit = WaitS(ctx, 150);
        while (!spec.Cases.All(c => tally.ContainsKey(c.Name)))
        {
            Ensure(waiting.Elapsed.TotalSeconds < limit, $"the match-all rule delivered only {Repr(Sorted(tally.Keys))}");
            await Collect(ctx, tallyUrl, tally);
            await Collect(ctx, probeUrl, probe);
        }

        // Every case has crossed the bus; hold the operator queue open for three times the primer's trip.
        var hold = FidelityTime.StartNew();
        var holdFor = Math.Max(10.0, 3 * latency);
        while (hold.Elapsed.TotalSeconds < holdFor)
        {
            await Collect(ctx, probeUrl, probe);
        }

        var delivered = probe.Keys.Where(k => k != "primer").ToHashSet();
        Ensure(delivered.SetEquals(wanted), $"the {spec.Noun} rule delivered {Repr(Sorted(delivered))}, expected {Repr(Sorted(wanted))}");
        foreach (var name in wanted)
        {
            var got = probe[name];
            var value = spec.Cases.First(c => c.Name == name).Value;
            var unaltered = Str(got["source"]) == source && Str(got["detail-type"]) == spec.Kind
                && (spec.Field is not null || JsonNode.DeepEquals(got["resources"], ToArray(sentResources[name])))
                && JsonNode.DeepEquals(got["detail"], Detail(spec, name, value));
            Ensure(unaltered, $"{Repr(name)} arrived altered: {Repr(got)}");
        }

        var expectedTally = spec.Cases.Select(c => c.Name).Append("primer").ToHashSet();
        Ensure(tally.Keys.ToHashSet().SetEquals(expectedTally), $"the match-all queue held {Repr(Sorted(tally.Keys))}");
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary><c>cap</c> seconds, shortened to leave headroom before the runner's own budget ends.</summary>
    private static double WaitS(FidelityContext ctx, double cap) => Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 45.0));

    /// <summary>Table ARNs in the check's own partition, Region and account for each path (when the value is a list of paths).</summary>
    private static List<string> Arns(string tablePrefix, string value) =>
        JsonNode.Parse(value) is JsonArray paths && paths.All(p => p is JsonValue v && v.TryGetValue<string>(out _))
            ? [.. paths.Select(p => tablePrefix + p!.GetValue<string>())]
            : [];

    private static JsonArray ToArray(List<string> items) => [.. items.Select(i => (JsonNode?)JsonValue.Create(i))];

    private static JsonObject Detail(Spec spec, string @case, string value)
    {
        var detail = new JsonObject { ["case"] = @case };
        if (spec.Field is not null)
        {
            detail[spec.Field] = JsonNode.Parse(value);
        }

        return detail;
    }

    private static PutEventsRequestEntry Entry(Spec spec, string bus, string source, string @case, string value, string tablePrefix) =>
        spec.Field is null
            ? new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = spec.Kind, Resources = Arns(tablePrefix, value), Detail = Dumps(Detail(spec, @case, value)) }
            : new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = spec.Kind, Detail = Dumps(Detail(spec, @case, value), ensureAscii: false) };

    /// <summary>A tagged queue of this check, with its delete registered; returns (url, arn).</summary>
    private static async Task<(string Url, string Arn)> OwnQueue(FidelityContext ctx, Spec spec, string role)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName($"sim2real-xsvc-{role}-"), Tags = new() { ["sim2real"] = spec.Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>A rule on <paramref name="bus"/> whose only target is the queue; the queue admits that rule alone.</summary>
    private static async Task Route(FidelityContext ctx, Spec spec, string bus, string name, JsonObject pattern, string url, string queueArn)
    {
        var events = ctx.Events;
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = name,
            EventBusName = bus,
            EventPattern = Dumps(pattern),
            State = RuleState.ENABLED,
            Tags = Tags(spec.Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "OwnRuleOnly",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } },
            }),
        };
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = Dumps(policy) } });
        var @out = await events.PutTargetsAsync(new PutTargetsRequest { Rule = name, EventBusName = bus, Targets = [new Target { Id = "own-queue", Arn = queueArn }] });
        Ensure(@out.FailedEntryCount == 0, $"PutTargets refused the queue target: {FailedTargets(@out)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = ["own-queue"] }), NotFound));
    }

    /// <summary>One receive: each event is kept by its detail case (duplicates collapse) and deleted.</summary>
    private static async Task Collect(FidelityContext ctx, string url, Dictionary<string, JsonObject> into)
    {
        var sqs = ctx.Sqs;
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        foreach (var msg in got.Messages ?? [])
        {
            var @event = JsonNode.Parse(msg.Body)!.AsObject();
            var @case = (@event["detail"] as JsonObject)?["case"]?.GetValue<string>() ?? "None";
            into.TryAdd(@case, @event);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }
    }
}
