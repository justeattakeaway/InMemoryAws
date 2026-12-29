// Translated from behavioral/events__sqs/check_or_of_anything_but_branches_withholds_only_events_every_branch_excludes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.or-of-anything-but-branches-withholds-only-events-every-branch-excludes</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrOfAnythingButBranchesWithholdsOnlyEventsEveryBranchExcludes
{
    private const string Check = "or-of-anything-but-branches-withholds-only-events-every-branch-excludes";

    // case -> (detail fields beside "case", whether the $or rule delivers it)
    private static readonly (string Case, string Fields, bool Delivered)[] Cases =
    [
        ("both-excluded", """{"color": "red", "size": "large"}""", false),
        ("color-escapes", """{"color": "blue", "size": "large"}""", true),
        ("size-escapes", """{"color": "red", "size": "small"}""", true),
        ("both-escape", """{"color": "blue", "size": "small"}""", true),
        ("color-excluded-size-absent", """{"color": "red"}""", false),
        ("size-excluded-color-absent", """{"size": "large"}""", false),
        ("size-absent-color-escapes", """{"color": "green"}""", true),
    ];

    /// <summary>
    /// A rule whose `$or` joins two `anything-but` branches delivers an event when either field
    /// escapes its exclusion and withholds it only when every branch excludes or lacks its field.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.or-of-anything-but-branches-withholds-only-events-every-branch-excludes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var source = FidelityContext.UniqueName("sim2real.orab.");
        var (bus, _) = await NewBus(ctx, "sim2real-orab-bus-", Check);

        var or = await ShapedQueue(ctx, "or");
        var all = await ShapedQueue(ctx, "all");
        var orPattern = new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["$or"] = JsonNode.Parse("""[{"detail": {"color": [{"anything-but": "red"}]}}, {"detail": {"size": [{"anything-but": "large"}]}}]"""),
        };
        await Route(ctx, bus, Dumps(orPattern), or);

        // The source-only twin receives every event and bounds how long the $or queue is watched.
        await Route(ctx, bus, EventsEveryEventControl.SourceOnly(source), all);

        // Both routes deliver before the graded events are sent.
        await Publish(ctx, bus, source, [("warm", """{"color": "blue", "size": "small"}""")]);
        await Collect(ctx, or, all, ["warm"], ["warm"], "warm-up");

        await Publish(ctx, bus, source, Cases.Select(c => (c.Case, c.Fields)));
        var start = FidelityTime.StartNew();
        var admitted = Cases.Where(c => c.Delivered).Select(c => c.Case).ToHashSet();
        var seen = await Collect(ctx, or, all, admitted, [.. Cases.Select(c => c.Case)], "graded events");
        var latency = start.Elapsed.TotalSeconds;

        // Keep reading for max(10 s, 3x the twin's latency) so a wrongly delivered event is caught.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            seen.UnionWith(await Drain(ctx, or));
        }

        var extra = seen.Except(admitted).Where(c => c != "warm").ToList();
        Ensure(
            extra.Count == 0,
            $"the $or rule delivered {Repr(Sorted(extra))}, which every anything-but branch excludes; " +
            $"it delivered {Repr(Sorted(seen))} in all");
        Ensure(seen.IsSupersetOf(admitted), $"the $or rule delivered only {Repr(Sorted(seen))}");
    }

    private static async Task<Queue> ShapedQueue(FidelityContext ctx, string role)
    {
        var queue = await NewQueue(ctx, $"sim2real-orab-{role}-", Check);
        EnsureQueueShape(ctx, queue);
        return queue;
    }

    /// <summary>A rule on <paramref name="bus"/> with <paramref name="pattern"/> whose one target is the queue, which admits only it.</summary>
    private static async Task Route(FidelityContext ctx, string bus, string pattern, Queue queue)
    {
        var (rule, ruleArn) = await NewRule(ctx, bus, "sim2real-orab-rule-", pattern, Check, state: RuleState.ENABLED);
        EnsureRuleArnShape(ctx, bus, rule, ruleArn);
        await Point(ctx, bus, rule, ruleArn, queue, "q", "PutTargets refused the queue");
    }

    /// <summary>The <c>case</c> of each event received in one short poll; each message is deleted.</summary>
    private static async Task<IEnumerable<string>> Drain(FidelityContext ctx, Queue queue) =>
        (await Pull(ctx, queue.Url, 2, visibilityTimeout: 120)).Select(e => DetailText(e, "case"));

    private static async Task Publish(FidelityContext ctx, string bus, string source, IEnumerable<(string Case, string Fields)> details)
    {
        var sent = await Put(ctx, [.. details.Select(d =>
        {
            var detail = Parse(d.Fields);
            detail["case"] = d.Case;
            return new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = "Garment", Detail = Dumps(detail) };
        })]);
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused an entry: {EventsFidelity.EntriesRepr(sent)}");
    }

    /// <summary>Poll both queues until each holds every case wanted of it; returns what the $or queue got.</summary>
    private static async Task<HashSet<string>> Collect(
        FidelityContext ctx, Queue or, Queue all, HashSet<string> wantOr, HashSet<string> wantAll, string what)
    {
        var seenOr = new HashSet<string>();
        var seenAll = new HashSet<string>();
        var budget = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0));
        var clock = FidelityTime.StartNew();
        while (!(wantOr.IsSubsetOf(seenOr) && wantAll.IsSubsetOf(seenAll)))
        {
            Ensure(
                clock.Elapsed.TotalSeconds < budget,
                $"{what}: queues received {ByQueue(seenOr, seenAll)}, expected at least {ByQueue(wantOr, wantAll)}");
            seenOr.UnionWith(await Drain(ctx, or));
            seenAll.UnionWith(await Drain(ctx, all));
        }

        return seenOr;
    }

    private static string ByQueue(HashSet<string> or, HashSet<string> all) =>
        Repr(new Dictionary<string, List<string>> { ["or"] = Sorted(or), ["all"] = Sorted(all) });
}
