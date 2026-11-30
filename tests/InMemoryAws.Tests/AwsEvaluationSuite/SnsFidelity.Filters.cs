using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The filter-policy checks' two shared shapes beyond <see cref="FilterDeliveries"/>: reading several
/// queues until each holds what it should and then for three times that long (<c>_gather</c> and
/// <c>_assert_drained</c>), and the unfiltered-queue barrier with a trailing matching publish
/// (<c>_labels_from</c> and <c>_depth</c>).
/// </summary>
public static partial class SnsFidelity
{
    /// <summary>A parsed JSON value as Python's <c>repr()</c> of what <c>json.loads</c> made of it.</summary>
    public static string ReprJson(JsonNode? node) =>
        node is null ? "None" : Py.Repr(System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(node.ToJsonString()));

    /// <summary>Sorted, as Python's <c>sorted(set(items))</c>.</summary>
    public static List<string> SortedSet(IEnumerable<string> items) => items.Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>The <c>label</c> of a JSON body.</summary>
    public static string LabelOf(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return (string)JsonNode.Parse(message.Body)!["label"]!;
    }

    /// <summary>
    /// <c>_labels_from</c>: what one short poll (2 s) received from <paramref name="url"/>, each read
    /// through <paramref name="label"/> (the body when it is not given), deleted with DeleteMessageBatch.
    /// </summary>
    public static async Task<List<string>> PollLabels(FidelityContext ctx, string url, Func<Message, string>? label = null) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2, batchDelete: true)).Select(label ?? (m => m.Body)).ToList();

    /// <summary>
    /// <c>_gather</c>: read every queue until each holds its wanted labels, then for max(10 s, 3L)
    /// more; returns everything each queue received.
    /// </summary>
    public static async Task<Dictionary<string, List<string>>> Gather(
        FidelityContext ctx, Dictionary<string, HashSet<string>> want, Func<Message, string>? label = null, double budgetS = 150.0)
    {
        ArgumentNullException.ThrowIfNull(want);
        var start = FidelityTime.StartNew();
        var seen = want.Keys.ToDictionary(url => url, _ => new List<string>());
        double? latency = null;
        while (true)
        {
            foreach (var url in want.Keys)
            {
                seen[url].AddRange(await PollLabels(ctx, url, label));
            }

            var elapsed = start.Elapsed.TotalSeconds;
            if (latency is null && want.All(w => w.Value.IsSubsetOf(seen[w.Key])))
            {
                latency = elapsed;
            }

            if (latency is { } l && elapsed >= l + Math.Max(10.0, 3 * l))
            {
                return seen;
            }

            if (latency is null && elapsed > budgetS)
            {
                var missing = want.ToDictionary(w => w.Key.Split('/')[^1], w => SortedSet(w.Value.Except(seen[w.Key])));
                throw Fail($"expected deliveries never arrived within {budgetS}s: {Py.Repr(missing)}");
            }
        }
    }

    /// <summary><c>_assert_drained</c>: the queue's own counters show no message left over beyond those received and deleted.</summary>
    public static async Task AssertDrained(FidelityContext ctx, string url, string what, double budgetS = 60.0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var deadline = FidelityTime.StartNew();
        var delay = 1.0;
        while (true)
        {
            var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            var counts = new Dictionary<string, int>
            {
                ["ApproximateNumberOfMessages"] = int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture),
                ["ApproximateNumberOfMessagesNotVisible"] = int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture),
            };
            if (counts.Values.All(v => v == 0))
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{what} queue still counts messages after its reads: {Py.Repr(counts)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }
    }

    /// <summary>The queue's (visible, in-flight) message counts: <c>_depth</c>.</summary>
    public static async Task<(int, int)> Depth(FidelityContext ctx, string url)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture));
    }

    /// <summary>One receive round (1 s): the labels of what arrived, each message deleted once read.</summary>
    public static async Task<List<string>> BodyLabels(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(LabelOf).ToList();

    /// <summary>
    /// The barrier shape of the body-filter checks, after every labelled body has been published
    /// (<paramref name="started"/> when the first was): wait for the unfiltered queue to hold every
    /// label, hold the filtered queue for max(10 s, 3L) and until it holds <paramref name="expected"/>,
    /// publish <paramref name="closer"/> (labelled <c>closer</c>, matching the filter) and wait for it,
    /// then until the filtered queue is empty. Returns the labels the filtered queue received, less
    /// <c>closer</c>. <paramref name="what"/> names the filtered queue in messages ("range", "prefix").
    /// </summary>
    public static async Task<HashSet<string>> BarrierDeliveries(
        FidelityContext ctx, FidelityStopwatch started, string topicArn, string allUrl, string filteredUrl,
        IReadOnlyCollection<string> labels, IReadOnlySet<string> expected, string what, string closer, string closerMissing)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(started);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(expected);
        // The unfiltered queue is the barrier: every withheld value had its chance to arrive.
        var all = labels.ToHashSet();
        var reachedAll = new HashSet<string>();
        while (!reachedAll.SetEquals(all))
        {
            Ensure(started.Elapsed < TimeSpan.FromSeconds(120),
                $"the unfiltered queue received only {Py.Repr(SortedSet(reachedAll))} of {Py.Repr(SortedSet(all))}");
            reachedAll.UnionWith(await BodyLabels(ctx, allUrl));
        }

        var latency = started.Elapsed.TotalSeconds;

        var reached = new List<string>();
        var hold = FidelityTime.StartNew();
        var holdFor = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency));
        while (hold.Elapsed < holdFor || !expected.IsSubsetOf(reached))
        {
            Ensure(hold.Elapsed < holdFor + TimeSpan.FromSeconds(120),
                $"the {what} queue received {Py.Repr(SortedSet(reached))}, never all of {Py.Repr(SortedSet(expected))}");
            reached.AddRange(await BodyLabels(ctx, filteredUrl));
        }

        // A matching publish sent after every near miss has been fanned out must arrive before
        // absence is graded, and the drained queue must then hold nothing visible or in flight.
        await ctx.Sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = closer });
        var closerBy = FidelityTime.StartNew();
        while (!reached.Contains("closer"))
        {
            Ensure(closerBy.Elapsed < TimeSpan.FromSeconds(120), closerMissing);
            reached.AddRange(await BodyLabels(ctx, filteredUrl));
        }

        var depthBy = FidelityTime.StartNew();
        while (await Depth(ctx, filteredUrl) is var depth && depth != (0, 0))
        {
            Ensure(depthBy.Elapsed < TimeSpan.FromSeconds(60), $"the drained {what} queue still reports {Py.Repr(depth)} (visible, in-flight) messages");
            reached.AddRange(await BodyLabels(ctx, filteredUrl));
        }

        var delivered = reached.ToHashSet();
        delivered.Remove("closer");
        return delivered;
    }
}
