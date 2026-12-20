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
/// The shape v1.0.4's <c>events</c> checks that grade one <c>detail.v</c> per case share (each Python
/// file carries its own copy of <c>_new_queue</c>, <c>_wire_rule</c>, <c>_publish</c>, <c>_read</c> and
/// <c>_verdict</c>): a "probe" rule with the pattern under test and a source-only catch-all, each
/// with a queue admitting only its rule. A warm-up event goes out until both rules delivered it; then
/// every case rides one PutEvents, the catch-all must deliver all of them, the probe queue is held
/// for <c>max(10, 3 x latency)</c>, and TestEventPattern must agree with delivery.
/// </summary>
public static class EventsValueBesideCatchAll
{
    /// <summary>One case: its name, <c>detail.v</c> as JSON (<see langword="null"/>: the field is absent) and whether the rule delivers it.</summary>
    public sealed record Case(string Name, string? Value, bool Hit);

    /// <summary>
    /// What a check varies: its id, the resource-name label (<c>sim2real-{Label}-</c>), the source
    /// prefix, the probe's <c>detail</c> pattern, the cases, the warm-up value (JSON) and the rule's
    /// description in the final mismatch (<c>"the {Noun} rule delivered ..."</c>).
    /// </summary>
    public sealed record Spec(string Check, string Label, string SourcePrefix, string DetailPattern, IReadOnlyList<Case> Cases, string Warm, string Noun);

    private const string DetailType = "pattern-probe";

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName(spec.SourcePrefix);
        var probe = new JsonObject { ["source"] = new JsonArray(source), ["detail"] = JsonNode.Parse(spec.DetailPattern) };

        var (probeUrl, probeArn) = await NewQueue(ctx, spec, "probe");
        var (controlUrl, controlArn) = await NewQueue(ctx, spec, "ctl");
        var bus = FidelityContext.UniqueName($"sim2real-{spec.Label}-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(spec.Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        await WireRule(ctx, spec, bus, "probe", probe, probeUrl, probeArn);
        await WireRule(ctx, spec, bus, "ctl", new JsonObject { ["source"] = new JsonArray(source) }, controlUrl, controlArn);

        // A new rule may take a moment to start matching: re-send a matching event until both
        // rules have delivered one, so the graded batch meets two live rules.
        var warmed = false;
        for (var send = 0; send < 5 && !warmed; send++)
        {
            await Publish(ctx, spec, bus, source, ["warm"]);
            var (warmProbe, warmControl) = (new HashSet<string>(), new HashSet<string>());
            for (var i = 0; i < 3; i++)
            {
                warmProbe.UnionWith(await Read(ctx, probeUrl));
                warmControl.UnionWith(await Read(ctx, controlUrl));
                if (warmProbe.Contains("warm") && warmControl.Contains("warm"))
                {
                    break;
                }
            }

            warmed = warmProbe.Contains("warm") && warmControl.Contains("warm");
        }

        Ensure(warmed, "neither rule delivered a matching warm-up event within 5 sends");

        var cases = spec.Cases.Select(c => c.Name).ToList();
        await Publish(ctx, spec, bus, source, cases);
        var start = FidelityTime.StartNew();
        var probeGot = new HashSet<string>();
        var controlGot = new HashSet<string>();
        while (!controlGot.IsSupersetOf(cases))
        {
            if (start.Elapsed.TotalSeconds > 120)
            {
                throw Fail($"the catch-all rule delivered only {Repr(Sorted(controlGot))} of {Repr(Sorted(cases))}");
            }

            controlGot.UnionWith(await Read(ctx, controlUrl));
            probeGot.UnionWith(await Read(ctx, probeUrl));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold the probe queue open well past the catch-all's own delivery time before reading
        // its contents as final.
        var hold = FidelityTime.StartNew();
        var holdFor = Math.Max(10.0, 3 * latency);
        while (hold.Elapsed.TotalSeconds < holdFor)
        {
            probeGot.UnionWith(await Read(ctx, probeUrl));
        }

        probeGot.Remove("warm");
        controlGot.Remove("warm");

        var expected = spec.Cases.Where(c => c.Hit).Select(c => c.Name).ToHashSet();
        Ensure(controlGot.SetEquals(cases), $"the catch-all rule delivered {Repr(Sorted(controlGot))}, expected every case");
        Ensure(
            probeGot.SetEquals(expected),
            $"the {spec.Noun} rule delivered {Repr(Sorted(probeGot))}, expected exactly {Repr(Sorted(expected))}");
        var disagree = new Dictionary<string, object?>();
        foreach (var c in cases)
        {
            var verdict = await Verdict(ctx, spec, probe, source, c);
            if (verdict != expected.Contains(c))
            {
                disagree[c] = verdict;
            }
        }

        Ensure(disagree.Count == 0, $"TestEventPattern disagreed with delivery on {Repr(disagree)}");
    }

    /// <summary><c>_detail(case)</c>: the warm-up event carries the one value the probe rule matches.</summary>
    private static JsonObject Detail(Spec spec, string @case)
    {
        var known = spec.Cases.FirstOrDefault(c => c.Name == @case);
        var value = known is null ? spec.Warm : known.Value;
        var detail = new JsonObject { ["case"] = @case };
        if (value is not null)
        {
            detail["v"] = JsonNode.Parse(value);
        }

        return detail;
    }

    /// <summary>A tagged queue owned by this run; returns (url, arn) with its delete registered.</summary>
    private static async Task<(string Url, string Arn)> NewQueue(FidelityContext ctx, Spec spec, string label)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName($"sim2real-{spec.Label}-{label}-"),
            Tags = new() { ["sim2real"] = spec.Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>A rule on <paramref name="bus"/> whose matches land in the queue, which admits only that rule.</summary>
    private static async Task WireRule(FidelityContext ctx, Spec spec, string bus, string label, JsonObject pattern, string url, string qarn)
    {
        var events = ctx.Events;
        var rule = FidelityContext.UniqueName($"sim2real-{spec.Label}-{label}-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(pattern),
            State = RuleState.ENABLED,
            Tags = Tags(spec.Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, qarn, ruleArn);
        var @out = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "sink", Arn = qarn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["sink"] }), NotFound));
        Ensure(@out.FailedEntryCount == 0, $"PutTargets refused the queue: {FailedTargets(@out)}");
    }

    private static async Task Publish(FidelityContext ctx, Spec spec, string bus, string source, List<string> cases)
    {
        var @out = await ctx.Events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. cases.Select(c => new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = DetailType, Detail = Dumps(Detail(spec, c)) })],
        });
        Ensure(@out.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(@out)}");
    }

    /// <summary>Cases carried by one long-poll receive; what was read is deleted.</summary>
    private static async Task<HashSet<string>> Read(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [];
        if (msgs.Count > 0)
        {
            await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. msgs.Select((m, i) => new DeleteMessageBatchRequestEntry { Id = i.ToString(CultureInfo.InvariantCulture), ReceiptHandle = m.ReceiptHandle })],
            });
        }

        return [.. msgs.Select(m => JsonNode.Parse(m.Body)!["detail"]!["case"]!.GetValue<string>())];
    }

    private static Task<bool> Verdict(FidelityContext ctx, Spec spec, JsonObject pattern, string source, string @case)
    {
        var envelope = new JsonObject
        {
            ["version"] = "0",
            ["id"] = "6f1c2e2a-0d4b-4c51-9a7e-3b8e2f0c9d11",
            ["detail-type"] = DetailType,
            ["source"] = source,
            ["account"] = ctx.Account,
            ["time"] = "2026-01-01T00:00:00Z",
            ["region"] = ctx.Region,
            ["resources"] = new JsonArray(),
            ["detail"] = Detail(spec, @case),
        };
        return EventsFidelity.Verdict(ctx, pattern, envelope);
    }
}
