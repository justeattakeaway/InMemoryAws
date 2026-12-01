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
/// The shape v1.0.2's <c>events__sqs</c> exists, <c>$or</c>, suffix and wildcard pattern checks share
/// (each Python file carries its own copy): a "probe" rule with the pattern under test and a
/// source-only "control" rule, each with a queue only it may send to. A warm-up event both rules
/// select goes out until both queues received one (<c>_warm</c>); then every case rides one
/// PutEvents, the control queue must receive all of them, and the probe queue exactly the selected
/// ones, held for three times the delivery latency and until its counters read zero.
/// </summary>
public static class EventsProbeBesideCatchAll
{
    /// <summary>One case: its probe id, the detail (a JSON object) and whether the pattern selects it.</summary>
    public sealed record Case(string Probe, string Detail, bool Hit);

    /// <summary>
    /// What a check varies: its source, detail-type, pattern, cases, warm-up detail, and the rule's
    /// name in the final mismatch (<c>"the {noun} rule delivered ..."</c>).
    /// </summary>
    public sealed record Spec(string Check, string Source, string Kind, string Pattern, IReadOnlyList<Case> Cases, string Warm, string Noun);

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var ev = ctx.Events;
        var sqs = ctx.Sqs;
        var tags = Tags(spec.Check);
        var graded = spec.Cases.Select(c => c.Probe).ToHashSet();

        var bus = FidelityContext.UniqueName("sim2real-xsvc-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = tags });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var rules = new Dictionary<string, string>();
        foreach (var (role, pattern) in new[] { ("probe", spec.Pattern), ("control", Dumps(new JsonObject { ["source"] = new JsonArray(spec.Source) })) })
        {
            var name = $"{bus}-{role}";
            var arn = (await ev.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, EventPattern = pattern, State = RuleState.ENABLED, Tags = tags })).RuleArn;
            ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
            var (url, qarn) = await QueueFor(ctx, spec.Check, arn);
            var resp = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = name, EventBusName = bus, Targets = [new Target { Id = "queue", Arn = qarn }] });
            ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = ["queue"] }), NotFound));
            Ensure(resp.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(resp)}");
            rules[role] = url;
        }

        await Warm(ctx, spec, bus, [.. rules.Values]);
        var selected = spec.Cases.Where(c => c.Hit).Select(c => c.Probe).ToHashSet();
        var sent = FidelityTime.StartNew();
        await Send(ctx, spec, bus, spec.Cases.Select(c => WithProbe(c.Detail, c.Probe)));

        var controlSeen = await Gather(ctx, rules["control"], graded, graded);
        Ensure(controlSeen.SetEquals(graded), $"the catch-all rule delivered {Repr(Sorted(controlSeen))}, expected {Repr(Sorted(graded))}");
        var probeSeen = await Gather(ctx, rules["probe"], selected, graded);
        var latency = sent.Elapsed.TotalSeconds;

        // Both rules took the same PutEvents call, so the slower of their deliveries bounds how late a
        // withheld event could still arrive; absence is held for three times that.
        var window = Math.Max(10.0, 3 * latency);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < window)
        {
            probeSeen.UnionWith((await Take(ctx, rules["probe"])).Where(graded.Contains));
        }

        var (late, counts) = await Drain(ctx, rules["probe"], graded);
        probeSeen.UnionWith(late);
        Ensure(!counts.Values.Any(v => v != 0), $"the rule's queue still reports {Repr(counts)} after every message was taken");
        Ensure(
            probeSeen.SetEquals(selected),
            $"the {spec.Noun} rule delivered {Repr(Sorted(probeSeen))} over {Math.Round(window, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture)}s, " +
            $"expected exactly {Repr(Sorted(selected))}");
    }

    /// <summary><c>dict(detail, probe=pid)</c>.</summary>
    private static string WithProbe(string detail, string probe)
    {
        var d = Parse(detail);
        d["probe"] = probe;
        return Dumps(d);
    }

    /// <summary>A queue that only the given rule may send to.</summary>
    private static async Task<(string Url, string Arn)> QueueFor(FidelityContext ctx, string check, string ruleArn)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-xsvc-q-"), Tags = new() { ["sim2real"] = check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await AllowEventBridge(ctx, url, arn, ruleArn);
        return (url, arn);
    }

    /// <summary>Probe ids of the events one long poll returns, each message deleted once taken.</summary>
    private static async Task<List<string>> Take(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 4 })).Messages ?? [];
        if (msgs.Count > 0)
        {
            var resp = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. msgs.Select((m, i) => new DeleteMessageBatchRequestEntry { Id = i.ToString(CultureInfo.InvariantCulture), ReceiptHandle = m.ReceiptHandle })],
            });
            Ensure(resp.Failed is not { Count: > 0 }, $"DeleteMessageBatch failed: {Repr(resp.Failed?.Select(f => f.Id).ToList())}");
        }

        return [.. msgs.Select(m => JsonNode.Parse(m.Body)!["detail"]!["probe"]!.GetValue<string>())];
    }

    private static async Task Send(FidelityContext ctx, Spec spec, string bus, IEnumerable<string> details)
    {
        var resp = await ctx.Events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. details.Select(d => new PutEventsRequestEntry { EventBusName = bus, Source = spec.Source, DetailType = spec.Kind, Detail = d })],
        });
        Ensure(resp.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(resp)}");
    }

    /// <summary>
    /// Publish an event both rules select until each queue has received one. A queue policy takes
    /// effect asynchronously and EventBridge reports no failure for a delivery it cannot make, so the
    /// graded events go out only once both paths delivered.
    /// </summary>
    private static async Task Warm(FidelityContext ctx, Spec spec, string bus, List<string> urls)
    {
        var pending = urls.ToHashSet();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Send(ctx, spec, bus, [WithProbe(spec.Warm, $"warm-{attempt}")]);
            for (var i = 0; i < 5; i++)
            {
                var still = new HashSet<string>();
                foreach (var u in pending)
                {
                    if ((await Take(ctx, u)).Count == 0)
                    {
                        still.Add(u);
                    }
                }

                pending = still;
                if (pending.Count == 0)
                {
                    return;
                }
            }
        }

        throw Fail($"{pending.Count} of 2 queues received no warm-up event in 6 rounds");
    }

    /// <summary>Graded ids seen once every id in <paramref name="want"/> has arrived at <paramref name="url"/>.</summary>
    private static async Task<HashSet<string>> Gather(FidelityContext ctx, string url, HashSet<string> want, HashSet<string> graded, double budgetS = 120.0)
    {
        var start = FidelityTime.StartNew();
        var seen = new HashSet<string>();
        while (!want.IsSubsetOf(seen))
        {
            seen.UnionWith((await Take(ctx, url)).Where(graded.Contains));
            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"after {Repr(budgetS)}s {Repr(url)} had {Repr(Sorted(seen))}, expected at least {Repr(Sorted(want))}");
            }
        }

        return seen;
    }

    /// <summary>(graded ids taken, queue counters) once both message counters read zero or the budget ends.</summary>
    private static async Task<(HashSet<string> Seen, Dictionary<string, int> Counts)> Drain(FidelityContext ctx, string url, HashSet<string> graded, double budgetS = 90.0)
    {
        var start = FidelityTime.StartNew();
        var seen = new HashSet<string>();
        while (true)
        {
            seen.UnionWith((await Take(ctx, url)).Where(graded.Contains));
            var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            var counts = attrs.ToDictionary(kv => kv.Key, kv => int.Parse(kv.Value, CultureInfo.InvariantCulture));
            if (!counts.Values.Any(v => v != 0) || start.Elapsed.TotalSeconds > budgetS)
            {
                return (seen, counts);
            }
        }
    }
}
