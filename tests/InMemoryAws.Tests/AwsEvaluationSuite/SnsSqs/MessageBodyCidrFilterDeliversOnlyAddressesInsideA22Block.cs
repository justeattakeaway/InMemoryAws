// Translated from behavioral/sns__sqs/check_message_body_cidr_filter_delivers_only_addresses_inside_a_22_block.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-cidr-filter-delivers-only-addresses-inside-a-22-block</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyCidrFilterDeliversOnlyAddressesInsideA22Block
{
    private const string Tag = "sns-body-cidr-22";

    private const string Block = "172.16.8.0/22";

    // label -> raw JSON body; the label rides inside the body so the queue side can name each one.
    private static readonly (string Label, string Body)[] Bodies =
    [
        ("first", "{\"label\": \"first\", \"peer\": {\"addr\": \"172.16.8.0\"}}"),
        ("last", "{\"label\": \"last\", \"peer\": {\"addr\": \"172.16.11.255\"}}"),
        ("inner", "{\"label\": \"inner\", \"peer\": {\"addr\": \"172.16.10.17\"}}"),
        ("above", "{\"label\": \"above\", \"peer\": {\"addr\": \"172.16.12.0\"}}"),
        ("below", "{\"label\": \"below\", \"peer\": {\"addr\": \"172.16.7.255\"}}"),
        ("word", "{\"label\": \"word\", \"peer\": {\"addr\": \"gateway\"}}"),
        ("absent", "{\"label\": \"absent\", \"peer\": {\"port\": 443}}"),
    ];

    private static readonly HashSet<string> Inside = ["first", "last", "inner"];

    /// <summary>
    /// With FilterPolicyScope MessageBody, a <c>cidr</c> /22 on a nested body key delivers the block's
    /// first, last and an inner address to the queue, and withholds the neighbours just outside it,
    /// a non-address string and a body without the key.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-cidr-filter-delivers-only-addresses-inside-a-22-block")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-cidr22-", Tag);
        var (allUrl, allArn) = await CreateQueue(ctx, "sim2real-xsvc-c22all-", Tag, topicArn);
        var (cidrUrl, cidrArn) = await CreateQueue(ctx, "sim2real-xsvc-c22flt-", Tag, topicArn);

        await Subscribe(ctx, topicArn, allArn, new() { ["RawMessageDelivery"] = "true" });
        var policy = new JsonObject { ["peer"] = new JsonObject { ["addr"] = new JsonArray(new JsonObject { ["cidr"] = Block }) } };
        var cidrSub = await Subscribe(ctx, topicArn, cidrArn, new()
        {
            ["RawMessageDelivery"] = "true", ["FilterPolicyScope"] = "MessageBody", ["FilterPolicy"] = policy.ToJsonString(),
        });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = cidrSub })).Attributes;
        Ensure(stored.GetValueOrDefault("FilterPolicyScope") == "MessageBody",
            $"the subscription's FilterPolicyScope reads {Py.Repr(stored.GetValueOrDefault("FilterPolicyScope"))}");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), policy),
            $"the stored FilterPolicy reads {Py.Repr(stored["FilterPolicy"])}, expected {{'peer': {{'addr': [{{'cidr': '{Block}'}}]}}}}");

        var started = FidelityTime.StartNew();
        foreach (var (_, body) in Bodies)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body });
        }

        // The unfiltered queue is the barrier: once it holds every publish, the filtered
        // subscription has had the same chance to receive each one.
        var labels = Bodies.Select(b => b.Label).ToHashSet();
        var reachedAll = new HashSet<string>();
        while (!reachedAll.SetEquals(labels))
        {
            Ensure(started.Elapsed < TimeSpan.FromSeconds(120),
                $"the unfiltered queue received only {Py.Repr(Sorted(reachedAll))} of {Py.Repr(Sorted(labels))}");
            reachedAll.UnionWith(await LabelsFrom(ctx, allUrl));
        }

        var latency = started.Elapsed.TotalSeconds;

        var reachedCidr = new List<string>();
        var hold = FidelityTime.StartNew();
        var holdFor = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency));
        while (hold.Elapsed < holdFor || !Inside.IsSubsetOf(reachedCidr))
        {
            Ensure(hold.Elapsed < holdFor + TimeSpan.FromSeconds(120),
                $"the cidr queue received {Py.Repr(Sorted(reachedCidr))}, never all of {Py.Repr(Sorted(Inside))}");
            reachedCidr.AddRange(await LabelsFrom(ctx, cidrUrl));
        }

        // An in-block publish sent after every outside one has been fanned out must arrive before
        // absence is graded, and the drained queue must then hold nothing visible or in flight.
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "{\"label\": \"closer\", \"peer\": {\"addr\": \"172.16.9.1\"}}" });
        var closerBy = FidelityTime.StartNew();
        while (!reachedCidr.Contains("closer"))
        {
            Ensure(closerBy.Elapsed < TimeSpan.FromSeconds(120), $"the cidr queue never received the trailing publish from inside {Block}");
            reachedCidr.AddRange(await LabelsFrom(ctx, cidrUrl));
        }

        var depthBy = FidelityTime.StartNew();
        while (await Depth(ctx, cidrUrl) is var depth && depth != (0, 0))
        {
            Ensure(depthBy.Elapsed < TimeSpan.FromSeconds(60), $"the drained cidr queue still reports {Py.Repr(depth)} (visible, in-flight) messages");
            reachedCidr.AddRange(await LabelsFrom(ctx, cidrUrl));
        }

        var delivered = reachedCidr.ToHashSet();
        delivered.Remove("closer");
        Ensure(delivered.SetEquals(Inside), $"a {Block} body filter delivered {Py.Repr(Sorted(delivered))}; expected exactly {Py.Repr(Sorted(Inside))}");
    }

    private static List<string> Sorted(IEnumerable<string> items) => items.Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>One receive round: the labels of what arrived, each message deleted once read.</summary>
    private static async Task<List<string>> LabelsFrom(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(m => (string)JsonNode.Parse(m.Body)!["label"]!).ToList();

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
}
