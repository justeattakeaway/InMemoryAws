using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.2's <c>events__sqs/check_events_*</c> probe-and-twin checks share (equals-ignore-case,
/// nested <c>$or</c>, null on a nested leaf, suffix; each Python file carries its own copy): a probe
/// queue and a twin queue, a bus, a rule for the pattern under test aimed at the probe queue and a
/// source-only twin rule aimed at the twin queue, each queue admitting only its own rule. The twin
/// receiving every case bounds how long the probe queue is watched.
/// </summary>
public static class EventsProbeAndTwin
{
    private static readonly string[] QueueGoneCodes = [QueueGone, "QueueDoesNotExist"];

    /// <summary>The bus and the two queues, with both rules routed.</summary>
    public sealed record Setup(string Bus, string ProbeUrl, string TwinUrl);

    /// <summary>The probe and twin queues, the bus, the probe rule (<paramref name="pattern"/>) and the twin rule (<c>{"source": [source]}</c>).</summary>
    public static async Task<Setup> Create(FidelityContext ctx, string check, string source, JsonObject pattern)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var (probeUrl, probeArn) = await Queue(ctx, check, "probe");
        var (twinUrl, twinArn) = await Queue(ctx, check, "twin");

        var bus = FidelityContext.UniqueName("sim2real-xsvc-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        await Route(ctx, check, bus, pattern, probeUrl, probeArn);
        await Route(ctx, check, bus, new JsonObject { ["source"] = new JsonArray(source) }, twinUrl, twinArn);
        return new Setup(bus, probeUrl, twinUrl);
    }

    /// <summary>
    /// The probe queue's envelopes by case, once the twin delivered every one of <paramref name="cases"/>
    /// (within 120 s) and the probe was watched for three times that latency (at least 10 s) and until
    /// every one of <paramref name="delivered"/> arrived (within 180 s of the start, else
    /// <c>"the {noun} rule delivered ..., still missing ..."</c>).
    /// </summary>
    public static async Task<Dictionary<string, JsonObject>> Collect(
        FidelityContext ctx, Setup setup, IReadOnlyCollection<string> cases, HashSet<string> delivered, string noun)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(delivered);

        // Every case reaches the source-only twin rule; that arrival bounds the wait on the probe.
        var all = cases.ToHashSet();
        var started = FidelityTime.StartNew();
        var twinSeen = new HashSet<string>();
        while (!twinSeen.SetEquals(all))
        {
            twinSeen.UnionWith((await Drain(ctx, setup.TwinUrl)).Select(e => e["detail"]!["case"]!.GetValue<string>()));
            Ensure(started.Elapsed < TimeSpan.FromSeconds(120), $"the source-only twin rule delivered only {Repr(Sorted(twinSeen))} of {Repr(Sorted(all))}");
        }

        var latency = started.Elapsed.TotalSeconds;

        var probe = new Dictionary<string, JsonObject>();
        var window = FidelityTime.StartNew();
        var windowLength = Math.Max(10.0, 3 * latency);
        while (window.Elapsed.TotalSeconds < windowLength || !delivered.IsSubsetOf(probe.Keys))
        {
            foreach (var env in await Drain(ctx, setup.ProbeUrl))
            {
                probe[env["detail"]!["case"]!.GetValue<string>()] = env;
            }

            Ensure(started.Elapsed < TimeSpan.FromSeconds(180), $"the {noun} rule delivered {Repr(Sorted(probe.Keys))}, still missing {Repr(Sorted(delivered))}");
        }

        return probe;
    }

    /// <summary>A tagged queue of this run; returns (url, arn) and registers its delete.</summary>
    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, string check, string label)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName($"sim2real-xsvc-{label}-"), Tags = new() { ["sim2real"] = check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGoneCodes));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>A rule on <paramref name="bus"/> sending <paramref name="pattern"/> matches to the queue, allowed by a policy on that rule.</summary>
    private static async Task Route(FidelityContext ctx, string check, string bus, JsonObject pattern, string url, string arn)
    {
        var events = ctx.Events;
        var name = FidelityContext.UniqueName("sim2real-xsvc-rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, EventPattern = Dumps(pattern), State = RuleState.ENABLED, Tags = Tags(check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, arn, ruleArn);
        var output = await events.PutTargetsAsync(new PutTargetsRequest { Rule = name, EventBusName = bus, Targets = [new Target { Id = "q", Arn = arn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = ["q"] }), NotFound));
        Ensure(output.FailedEntryCount == 0, $"PutTargets refused the queue: {FailedTargets(output)}");
    }

    /// <summary>One short receive; deletes what it read and returns the delivered event envelopes.</summary>
    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [];
        foreach (var m in msgs)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return [.. msgs.Select(m => Parse(m.Body))];
    }
}
