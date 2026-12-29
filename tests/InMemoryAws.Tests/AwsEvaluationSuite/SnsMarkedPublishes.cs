using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Two shapes of filter-policy check. In one, every publish carries a unique marker and a filtered
/// queue is read beside an unfiltered one; in the other a single filtered raw queue is probed until
/// live, sent labelled cases, and held for three delivery latencies.
/// </summary>
public static class SnsMarkedPublishes
{
    /// <summary>A topic named <paramref name="prefix"/> plus a unique suffix, whose TopicArn is held to its form.</summary>
    public static async Task<string> MarkedTopic(FidelityContext ctx, string prefix, string check)
    {
        var topicName = FidelityContext.UniqueName(prefix);
        var topicArn = await TopicNamed(ctx, topicName, check);
        EnsureFullMatch(ArnPattern(ctx, "sns", topicName), topicArn, $"CreateTopic returned TopicArn {Py.Repr(topicArn)} for topic {topicName}");
        return topicArn;
    }

    /// <summary>A queue <c>sim2real-xsvc-<paramref name="part"/>-…</c> admitting this topic only; returns (url, arn).</summary>
    public static async Task<(string Url, string Arn)> MarkedQueue(FidelityContext ctx, string topicArn, string part, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var qname = FidelityContext.UniqueName($"sim2real-xsvc-{part}-");
        var (url, arn) = await QueueNamed(ctx, qname, check,
            urlMessage: u => $"CreateQueue returned QueueUrl {Py.Repr(u)}, not a URL ending /{ctx.Account}/{qname}",
            arnMessage: a => $"GetQueueAttributes returned QueueArn {Py.Repr(a)} for queue {qname}");
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    /// <summary>
    /// A raw-delivery subscription of the queue with <paramref name="extra"/> attributes, its
    /// SubscriptionArn held to its form (<paramref name="label"/> names it in the message, when given).
    /// </summary>
    public static async Task<string> MarkedSubscription(
        FidelityContext ctx, string topicArn, string queueArn, string label = "", params (string Name, string Value)[] extra)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var arn = (await sns.SubscribeAsync(RawSubscribe(topicArn, queueArn, extra))).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = arn }), "NotFound"));
        EnsureFullMatch($"{System.Text.RegularExpressions.Regex.Escape(topicArn)}:{UuidPattern}", arn,
            $"Subscribe returned {label}SubscriptionArn {Py.Repr(arn)}, not the topic ARN plus a UUID");
        return arn;
    }

    /// <summary>What one short receive (1 s) held, each message read through <paramref name="marker"/> and deleted.</summary>
    public static async Task<HashSet<string>> Markers(FidelityContext ctx, string url, Func<Message, string>? marker = null) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(marker ?? (m => m.Body)).ToHashSet();

    /// <summary>
    /// Publish an admitted probe, marked <paramref name="stem"/>, the attempt and a unique suffix,
    /// until the filtered queue holds it: 8 attempts, each read for 15 s.
    /// </summary>
    public static async Task UntilProbeArrives(
        FidelityContext ctx, string url, string stem, Func<string, Task> publish, string never, Func<Message, string>? marker = null)
    {
        ArgumentNullException.ThrowIfNull(publish);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var probe = FidelityContext.UniqueName($"{stem}{attempt}-");
            await publish(probe);
            var stop = FidelityTime.StartNew();
            while (stop.Elapsed < TimeSpan.FromSeconds(15))
            {
                if ((await Markers(ctx, url, marker)).Contains(probe))
                {
                    return;
                }
            }
        }

        throw Fail(never);
    }

    /// <summary>
    /// After every marker was published (the first at <paramref name="started"/>): read the unfiltered
    /// and the filtered queue until one holds every marker and the other every admitted one (120 s,
    /// failing with <paramref name="late"/> of what each held), then the filtered one for max(10 s, 3L)
    /// more. Returns the check's markers each queue received.
    /// </summary>
    public static async Task<(HashSet<string> All, HashSet<string> Filtered)> MarkersOnBoth(
        FidelityContext ctx, FidelityStopwatch started, string allUrl, string filteredUrl, IReadOnlyCollection<string> sent,
        IReadOnlySet<string> admitted, Func<HashSet<string>, HashSet<string>, string> late, Func<Message, string>? marker = null)
    {
        ArgumentNullException.ThrowIfNull(started);
        ArgumentNullException.ThrowIfNull(admitted);
        ArgumentNullException.ThrowIfNull(late);
        HashSet<string> all = [], filtered = [];
        while (!all.SetEquals(sent) || !admitted.IsSubsetOf(filtered))
        {
            if (started.Elapsed > TimeSpan.FromSeconds(120))
            {
                throw Fail(late(all, filtered));
            }

            all.UnionWith((await Markers(ctx, allUrl, marker)).Intersect(sent));
            filtered.UnionWith((await Markers(ctx, filteredUrl, marker)).Intersect(sent));
        }

        var lag = started.Elapsed.TotalSeconds;

        // Read on for three unfiltered latencies so a withheld publish that arrives late is caught.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * lag)))
        {
            filtered.UnionWith((await Markers(ctx, filteredUrl, marker)).Intersect(sent));
        }

        return (all, filtered);
    }

    /// <summary>
    /// The topic and queue of a single-queue check, both named <paramref name="prefix"/> plus a unique
    /// suffix; each URL and ARN is held to the documented form. Returns (topic, url, queue ARN).
    /// </summary>
    public static async Task<(string Topic, string Url, string QueueArn)> LabelledRoute(FidelityContext ctx, string prefix, string mark)
    {
        var topicName = FidelityContext.UniqueName(prefix);
        var topic = await TopicNamed(ctx, topicName, mark);
        EnsureFullMatch(ArnPattern(ctx, "sns", topicName, "arn:aws"), topic, "CreateTopic TopicArn is not of the documented form");

        var (url, queueArn) = await QueueNamed(ctx, FidelityContext.UniqueName(prefix), mark,
            gone: ["AWS.SimpleQueueService.NonExistentQueue"],
            urlMessage: _ => "CreateQueue QueueUrl is not of the documented form",
            arnMessage: _ => "QueueArn is not of the documented form", partition: "arn:aws");
        await AllowTopic(ctx, url, queueArn, topic);
        return (topic, url, queueArn);
    }

    /// <summary>The queue's raw subscription filtered by <paramref name="policy"/>; its ARN is held to the documented form.</summary>
    public static async Task<string> LabelledSubscription(FidelityContext ctx, string topic, string queueArn, string policy)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var sub = (await sns.SubscribeAsync(RawSubscribe(topic, queueArn, ("FilterPolicy", policy)))).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));
        EnsureFullMatch($"{System.Text.RegularExpressions.Regex.Escape(topic)}:{UuidPattern}", sub,
            "Subscribe SubscriptionArn is not of the documented form");
        return sub;
    }

    /// <summary>Asserts the subscription's stored FilterPolicy is <paramref name="policy"/>.</summary>
    public static async Task EnsureStoredPolicy(FidelityContext ctx, string sub, string policy)
    {
        var stored = await SubscriptionAttributes(ctx, sub);
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), JsonNode.Parse(policy)),
            $"stored FilterPolicy {Py.Repr(stored["FilterPolicy"])}");
    }

    /// <summary>Publish <c>{"label": label}</c> with one message attribute.</summary>
    public static async Task PublishLabelled(FidelityContext ctx, string topic, string label, string attribute, string dataType, string value)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        await ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = $"{{\"label\": \"{label}\"}}",
            MessageAttributes = new() { [attribute] = new() { DataType = dataType, StringValue = value } },
        });
    }

    /// <summary>
    /// Repeat a matching probe until one lands (<paramref name="noProbe"/> after ten), send the cases,
    /// read until every admitted label arrived (within <paramref name="budgetS"/> of
    /// <paramref name="started"/>), hold for max(10 s, 3L), and drain until the queue counts nothing.
    /// Returns the labels delivered, probes left out.
    /// </summary>
    public static async Task<HashSet<string>> LabelsDelivered(
        FidelityContext ctx, string url, FidelityStopwatch started, double budgetS, Func<string, Task> publishProbe, string noProbe,
        Func<Task> publishCases, IReadOnlySet<string> admitted)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(started);
        ArgumentNullException.ThrowIfNull(publishProbe);
        ArgumentNullException.ThrowIfNull(publishCases);
        ArgumentNullException.ThrowIfNull(admitted);
        async Task<List<string>> Labels() => (await ReceiveAndDelete(ctx, url, waitSeconds: 2)).Select(LabelOf).ToList();

        // A new subscription can miss its first publishes: repeat a matching probe until one lands.
        var live = false;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await publishProbe($"probe-{attempt}");
            if ((await Labels()).Any(lb => lb.StartsWith("probe-", StringComparison.Ordinal)))
            {
                live = true;
                break;
            }
        }

        Ensure(live, noProbe);

        var sent = FidelityTime.StartNew();
        await publishCases();
        var seen = new HashSet<string>();
        while (!admitted.IsSubsetOf(seen))
        {
            Ensure(started.Elapsed < TimeSpan.FromSeconds(budgetS),
                $"after {Py.Repr(budgetS)}s only {Py.Repr(SortedSet(seen))} of {Py.Repr(SortedSet(admitted))} arrived");
            seen.UnionWith(await Labels());
        }

        var latency = sent.Elapsed.TotalSeconds;
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            seen.UnionWith(await Labels());
        }

        // Any message still arriving while the counters settle is graded too.
        var until = FidelityTime.StartNew();
        Dictionary<string, string> depth;
        while (true)
        {
            depth = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            if (depth.Values.All(v => v == "0") || until.Elapsed >= TimeSpan.FromSeconds(60))
            {
                break;
            }

            seen.UnionWith(await Labels());
        }

        Ensure(depth.Count == 2 && depth.Values.All(v => v == "0"), $"after the hold the queue still counts {Py.Repr(depth)}");
        seen.RemoveWhere(lb => lb.StartsWith("probe-", StringComparison.Ordinal));
        return seen;
    }
}
