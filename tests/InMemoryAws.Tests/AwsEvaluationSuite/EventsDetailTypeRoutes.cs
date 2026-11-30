using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The setup v1.0.2's <c>events/check_*</c> pattern-grammar checks share (anything-but operand types,
/// exists on resources, the suffix checks; each Python file carries its own copy): one queue that only
/// rules on the check's own bus may send to (<c>_sink_queue</c>), one rule per detail-type, each
/// judging only its own detail-type (<c>_routed_rule</c>), and <c>_collect</c>, which polls the queue
/// for the <c>detail.case</c> of every delivery.
/// </summary>
public static class EventsDetailTypeRoutes
{
    /// <summary>
    /// A bus (<c>sim2real-{slug}-bus-</c>), a queue (<c>sim2real-{slug}-q-</c>) whose policy admits
    /// every rule on that bus, and one rule (<c>sim2real-{slug}-rule-</c>) per detail-type, matching
    /// <c>{"detail-type": [type], **fragment}</c>, each aimed at the queue. Returns the bus and the queue URL.
    /// </summary>
    public static async Task<(string Bus, string QueueUrl)> Setup(
        FidelityContext ctx, string check, string slug, IEnumerable<(string DetailType, JsonObject Fragment)> patterns)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(patterns);
        var (bus, busArn) = await CreateBus(ctx, $"sim2real-{slug}-bus-", check);
        var (url, queueArn) = await CreateQueue(ctx, $"sim2real-{slug}-q-", check);
        await AllowEventBridge(ctx, url, queueArn, RuleArnPrefix(busArn) + "*", like: true);
        foreach (var (detailType, fragment) in patterns)
        {
            var pattern = new JsonObject { ["detail-type"] = new JsonArray(detailType) };
            foreach (var (key, value) in fragment)
            {
                pattern[key] = value?.DeepClone();
            }

            await RoutedRule(ctx, bus, $"sim2real-{slug}-rule-", Dumps(pattern), check, queueArn);
        }

        return (bus, url);
    }

    /// <summary>
    /// <c>_collect</c>: the case ids the queue receives, polled until every wanted one arrived, then
    /// drained twice more. The poll gives up at <c>min(240, time_left() - 60)</c> seconds, as the
    /// Python does, raising <paramref name="neverArrived"/> with the missing cases.
    /// </summary>
    public static async Task<HashSet<string>> Collect(FidelityContext ctx, string url, HashSet<string> wanted, string neverArrived = "matching events never arrived")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(wanted);
        var deadline = TimeSpan.FromSeconds(Math.Min(240.0, ctx.TimeLeftSeconds - 60.0));
        var started = FidelityTime.StartNew();
        var got = new HashSet<string>();
        while (!wanted.IsSubsetOf(got))
        {
            if (started.Elapsed > deadline)
            {
                throw Fail($"{neverArrived}: {Repr(Sorted(wanted.Except(got)))}");
            }

            got.UnionWith(await Arrivals(ctx, url, 1));
        }

        // Every non-match rode in the same PutEvents burst as the matches its rule already delivered;
        // these last long polls only catch a straggler from that burst.
        for (var i = 0; i < 2; i++)
        {
            got.UnionWith(await Arrivals(ctx, url, 2));
        }

        return got;
    }

    private static async Task<HashSet<string>> Arrivals(FidelityContext ctx, string url, int waitSeconds) =>
        (await ReceiveBodies(ctx, url, waitSeconds)).Select(b => DetailString(b, "case")!).ToHashSet();
}
