// Translated from behavioral/sns__sqs/check_attribute_cidr_filter_with_prefix_length_32_is_rejected_and_31_delivers_its_pair.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.attribute-cidr-filter-with-prefix-length-32-is-rejected-and-31-delivers-its-pair</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeCidrFilterWithPrefixLength32IsRejectedAnd31DeliversItsPair
{
    private const string Tag = "sns-attr-cidr-len";

    private static readonly JsonObject HostPolicy = new() { ["origin"] = new JsonArray(new JsonObject { ["cidr"] = "192.168.40.7/32" }) };

    private static readonly JsonObject PairPolicy = new() { ["origin"] = new JsonArray(new JsonObject { ["cidr"] = "192.168.40.6/31" }) };

    private static readonly (string?, string?) SubscribeRefusal =
        ("InvalidParameter", "Invalid parameter: Attributes Reason: FilterPolicy: IPv4 mask bits must be < 32");

    private static readonly (string?, string?) UpdateRefusal = ("InvalidParameter", "Invalid parameter: FilterPolicy: IPv4 mask bits must be < 32");

    // label -> the String attribute value each publish carries; a /31 at .6 spans .6 and .7.
    private static readonly (string Label, string Origin)[] Origins =
        [("low", "192.168.40.6"), ("high", "192.168.40.7"), ("after", "192.168.40.8"), ("before", "192.168.40.5")];

    private static readonly HashSet<string> Pair = ["low", "high"];

    /// <summary>
    /// A message-attribute <c>cidr</c> with IPv4 prefix length 32 is refused by Subscribe and by
    /// SetSubscriptionAttributes, leaving no subscription or stored policy behind, while /31 is
    /// accepted and delivers exactly the two addresses of its block to the queue.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.attribute-cidr-filter-with-prefix-length-32-is-rejected-and-31-delivers-its-pair")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-cidrlen-", Tag);
        var (allUrl, allArn) = await CreateQueue(ctx, "sim2real-xsvc-clenall-", Tag, topicArn);
        var (pairUrl, pairArn) = await CreateQueue(ctx, "sim2real-xsvc-clenflt-", Tag, topicArn);

        await Subscribe(ctx, topicArn, allArn, new() { ["RawMessageDelivery"] = "true" });

        var refused = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = pairArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = HostPolicy.ToJsonString() },
        }));
        Ensure(refused == SubscribeRefusal, $"Subscribe with a /32 cidr answered {Py.Repr(refused)}");
        var listed = await Endpoints(ctx, topicArn);
        Ensure(listed.SequenceEqual([allArn]),
            $"after the refused Subscribe the topic lists {listed.Count} subscription(s); " +
            "only the unfiltered queue's should exist");

        var pairSub = await Subscribe(ctx, topicArn, pairArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = PairPolicy.ToJsonString() });

        var refusedAgain = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = pairSub, AttributeName = "FilterPolicy", AttributeValue = HostPolicy.ToJsonString(),
        }));
        Ensure(refusedAgain == UpdateRefusal, $"SetSubscriptionAttributes with a /32 cidr answered {Py.Repr(refusedAgain)}");
        var kept = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = pairSub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(kept["FilterPolicy"]), PairPolicy),
            $"the refused update left FilterPolicy reading {Py.Repr(kept["FilterPolicy"])}");

        var started = FidelityTime.StartNew();
        foreach (var (label, origin) in Origins)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = $"from {label}",
                MessageAttributes = new()
                {
                    ["origin"] = new SnsMessageAttributeValue { DataType = "String", StringValue = origin },
                    ["label"] = new SnsMessageAttributeValue { DataType = "String", StringValue = label },
                },
            });
        }

        // The unfiltered queue is the barrier for the filtered one.
        var allLabels = Origins.Select(o => o.Label).ToHashSet();
        var reachedAll = new HashSet<string>();
        while (!reachedAll.SetEquals(allLabels))
        {
            Ensure(started.Elapsed < TimeSpan.FromSeconds(120),
                $"the unfiltered queue received only {Py.Repr(reachedAll.Order(StringComparer.Ordinal).ToList())} of {Py.Repr(allLabels.Order(StringComparer.Ordinal).ToList())}");
            reachedAll.UnionWith(await LabelsFrom(ctx, allUrl));
        }

        var latency = started.Elapsed.TotalSeconds;

        var reachedPair = new List<string>();
        var hold = FidelityTime.StartNew();
        var holdFor = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency));
        while (hold.Elapsed < holdFor || !Pair.IsSubsetOf(reachedPair))
        {
            Ensure(hold.Elapsed < holdFor + TimeSpan.FromSeconds(120),
                $"the /31 queue received {Py.Repr(reachedPair.Distinct().Order(StringComparer.Ordinal).ToList())}, never all of {Py.Repr(Pair.Order(StringComparer.Ordinal).ToList())}");
            reachedPair.AddRange(await LabelsFrom(ctx, pairUrl));
        }

        // A publish from inside the /31 sent after the outside ones have been fanned out must arrive
        // before absence is graded, and the drained queue must then hold nothing visible or in flight.
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = "from closer",
            MessageAttributes = new()
            {
                ["origin"] = new SnsMessageAttributeValue { DataType = "String", StringValue = "192.168.40.7" },
                ["label"] = new SnsMessageAttributeValue { DataType = "String", StringValue = "closer" },
            },
        });
        var closerBy = FidelityTime.StartNew();
        while (!reachedPair.Contains("closer"))
        {
            Ensure(closerBy.Elapsed < TimeSpan.FromSeconds(120), "the /31 queue never received the trailing publish from inside its block");
            reachedPair.AddRange(await LabelsFrom(ctx, pairUrl));
        }

        var depthBy = FidelityTime.StartNew();
        while (await Depth(ctx, pairUrl) is var depth && depth != (0, 0))
        {
            Ensure(depthBy.Elapsed < TimeSpan.FromSeconds(60), $"the drained /31 queue still reports {Py.Repr(depth)} (visible, in-flight) messages");
            reachedPair.AddRange(await LabelsFrom(ctx, pairUrl));
        }

        var delivered = reachedPair.ToHashSet();
        delivered.Remove("closer");
        Ensure(delivered.SetEquals(Pair),
            $"a /31 attribute filter delivered {Py.Repr(delivered.Order(StringComparer.Ordinal).ToList())}; expected exactly {Py.Repr(Pair.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>One receive round: the label attribute of each arrival, deleted once read.</summary>
    private static async Task<List<string>> LabelsFrom(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1, messageAttributeNames: ["label"]))
        .Select(m => m.MessageAttributes["label"].StringValue).ToList();

    /// <summary>The queue's (visible, in-flight) message counts.</summary>
    private static async Task<(int, int)> Depth(FidelityContext ctx, string url)
    {
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<List<string>> Endpoints(FidelityContext ctx, string topicArn)
    {
        var endpoints = new List<string>();
        await foreach (var page in ctx.Sns.Paginators.ListSubscriptionsByTopic(new ListSubscriptionsByTopicRequest { TopicArn = topicArn }).Responses)
        {
            endpoints.AddRange((page.Subscriptions ?? []).Select(s => s.Endpoint));
        }

        return endpoints.Order(StringComparer.Ordinal).ToList();
    }
}
