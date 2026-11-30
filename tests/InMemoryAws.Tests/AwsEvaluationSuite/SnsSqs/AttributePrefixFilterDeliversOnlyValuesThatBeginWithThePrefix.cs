// Translated from behavioral/sns__sqs/check_attribute_prefix_filter_delivers_only_values_that_begin_with_the_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.attribute-prefix-filter-delivers-only-values-that-begin-with-the-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributePrefixFilterDeliversOnlyValuesThatBeginWithThePrefix
{
    private const string Check = "attribute-prefix-filter-delivers-only-values-that-begin-with-the-prefix";

    private static readonly JsonObject Policy = new() { ["event"] = new JsonArray(new JsonObject { ["prefix"] = "order-" }) };

    // attribute value -> whether the prefix operator must deliver it
    private static readonly (string Value, bool Delivered)[] Cases =
        [("order-placed", true), ("order-", true), ("Order-placed", false), ("reorder-placed", false)];

    /// <summary>
    /// An attribute filter <c>{"prefix": "order-"}</c> delivers a value beginning with <c>order-</c>, the bare
    /// prefix included, and withholds one differing only in case or with a leading character.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.attribute-prefix-filter-delivers-only-values-that-begin-with-the-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-pfx-", Check);
        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-pfx-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-pfx-c-", Check, topicArn);
        var filteredSub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy.ToJsonString() });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = filteredSub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), Policy),
            $"the subscription stored FilterPolicy {Py.Repr(stored["FilterPolicy"])}, expected {{'event': [{{'prefix': 'order-'}}]}}");
        Ensure(stored["FilterPolicyScope"] == "MessageAttributes", $"an unscoped policy reported scope {Py.Repr(stored["FilterPolicyScope"])}");

        await Prime(ctx, topicArn, filteredUrl, FidelityContext.UniqueName("warm-"));

        var markers = Cases.ToDictionary(_ => FidelityContext.UniqueName("m-"), c => c.Value);
        var deliveredValues = Cases.Where(c => c.Delivered).Select(c => c.Value).ToHashSet();
        var expected = markers.Where(m => deliveredValues.Contains(m.Value)).Select(m => m.Key).ToHashSet();
        var start = FidelityTime.StartNew();
        foreach (var (marker, value) in markers)
        {
            await Publish(ctx, topicArn, marker, value);
        }

        var controlSeen = new HashSet<string>();
        var filteredSeen = new HashSet<string>();
        while (!controlSeen.SetEquals(markers.Keys) || !expected.IsSubsetOf(filteredSeen))
        {
            if (start.Elapsed > TimeSpan.FromSeconds(120))
            {
                throw Fail($"after 120 s the control queue held {controlSeen.Count}/{markers.Count} markers, " +
                           $"the filtered queue {filteredSeen.Intersect(expected).Count()}/{expected.Count} expected ones");
            }

            controlSeen.UnionWith((await Take(ctx, controlUrl)).Where(markers.ContainsKey));
            filteredSeen.UnionWith((await Take(ctx, filteredUrl)).Where(markers.ContainsKey));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold the filtered queue open for longer than the control path took, so a late leak is seen.
        var holdUntil = FidelityTime.StartNew();
        while (holdUntil.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            filteredSeen.UnionWith((await Take(ctx, filteredUrl)).Where(markers.ContainsKey));
        }

        var delivered = filteredSeen.Select(m => markers[m]).Order(StringComparer.Ordinal).ToList();
        var want = deliveredValues.Order(StringComparer.Ordinal).ToList();
        Ensure(delivered.SequenceEqual(want), $"the prefix filter delivered values {Py.Repr(delivered)}; expected exactly {Py.Repr(want)}");
        Ensure(controlSeen.SetEquals(markers.Keys), $"the unfiltered subscription received {controlSeen.Count} of {markers.Count} messages");
    }

    private static Task Publish(FidelityContext ctx, string topicArn, string marker, string value) =>
        ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = marker,
            MessageAttributes = new() { ["event"] = new SnsMessageAttributeValue { DataType = "String", StringValue = value } },
        });

    /// <summary>One long poll; every body received is deleted and returned.</summary>
    private static async Task<List<string>> Take(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2, batchDelete: true, messageAttributeNames: ["All"])).Select(m => m.Body).ToList();

    /// <summary>Publish a matching marker until the filtered subscription delivers it, so it is live.</summary>
    private static async Task Prime(FidelityContext ctx, string topicArn, string filteredUrl, string marker)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Publish(ctx, topicArn, marker, "order-warmup");
            var deadline = FidelityTime.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(20))
            {
                if ((await Take(ctx, filteredUrl)).Contains(marker))
                {
                    return;
                }
            }
        }

        throw Fail("the filtered subscription never delivered a matching warm-up");
    }
}
