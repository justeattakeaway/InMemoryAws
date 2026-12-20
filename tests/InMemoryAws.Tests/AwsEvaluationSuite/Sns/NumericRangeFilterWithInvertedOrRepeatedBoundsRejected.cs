// Translated from behavioral/sns/check_numeric_range_filter_with_inverted_or_repeated_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.numeric-range-filter-with-inverted-or-repeated-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericRangeFilterWithInvertedOrRepeatedBoundsRejected
{
    private const string Check = "numeric-range-filter-with-inverted-or-repeated-bounds-rejected";

    private static readonly JsonNode Kept = JsonNode.Parse("""{"weight": [{"numeric": [">", 5, "<", 10]}]}""")!;

    private static readonly JsonNode Inverted = JsonNode.Parse("""{"weight": [{"numeric": [">", 10, "<", 5]}]}""")!;

    private static readonly JsonNode TwoLower = JsonNode.Parse("""{"weight": [{"numeric": [">", 1, ">=", 5]}]}""")!;

    /// <summary>
    /// A numeric filter range whose lower bound is not below its upper bound, or that names two
    /// lower bounds, is refused on Subscribe and SetSubscriptionAttributes and changes nothing.
    /// </summary>
    [Test]
    [DisplayName("sns.numeric-range-filter-with-inverted-or-repeated-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-sns-rng-", Check);

        var (_, keptArn) = await CreateQueue(ctx, "sim2real-sns-rng-kept-", Check);
        var sub = await Subscribe(ctx, topic, keptArn, new() { ["FilterPolicy"] = PyDumps(Kept, compact: true) });
        var stored = await StoredFilterPolicy(ctx, sub);
        Ensure(JsonNode.DeepEquals(stored, Kept), $"the ordered range must be stored as given, read {ReprJson(stored)}");

        (string Label, JsonNode Policy, string Message)[] refusals =
        [
            ("inverted", Inverted, "Invalid parameter: FilterPolicy: Bottom must be less than top" +
                $"\n at [Source: (String)\"{PyDumps(Inverted, compact: true)}\"; line: 1, column: 37]"),
            ("two lower bounds", TwoLower, "Invalid parameter: FilterPolicy: Bad numeric range operator: >=" +
                $"\n at [Source: (String)\"{PyDumps(TwoLower, compact: true)}\"; line: 1, column: 34]"),
        ];
        foreach (var (label, policy, message) in refusals)
        {
            var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
            {
                SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = PyDumps(policy, compact: true),
            }));
            Ensure(got == ("InvalidParameter", message),
                $"SetSubscriptionAttributes with the {label} range: expected InvalidParameter {Py.Repr(message)}, got {Py.Repr(got)}");
            stored = await StoredFilterPolicy(ctx, sub);
            Ensure(JsonNode.DeepEquals(stored, Kept), $"the refused {label} range replaced the stored policy: {ReprJson(stored)}");
        }

        var (_, otherArn) = await CreateQueue(ctx, "sim2real-sns-rng-other-", Check);
        foreach (var (label, policy, message) in refusals)
        {
            var subscribeMsg = ReplaceFirst(message, "Invalid parameter: ", "Invalid parameter: Attributes Reason: ");
            var got = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
            {
                TopicArn = topic, Protocol = "sqs", Endpoint = otherArn, ReturnSubscriptionArn = true,
                Attributes = new() { ["FilterPolicy"] = PyDumps(policy, compact: true) },
            }));
            Ensure(got == ("InvalidParameter", subscribeMsg),
                $"Subscribe with the {label} range: expected InvalidParameter {Py.Repr(subscribeMsg)}, got {Py.Repr(got)}");
            // A refused Subscribe creates nothing: the listing holds only the original subscription.
            await ListingSettlesOn(ctx, topic, [sub]);
        }

        // The refused input's legal neighbour: the same queue with the bounds in order subscribes.
        var @fixed = await Subscribe(ctx, topic, otherArn, new() { ["FilterPolicy"] = PyDumps(Kept, compact: true) });
        await ListingSettlesOn(ctx, topic, [sub, @fixed]);
        stored = await StoredFilterPolicy(ctx, @fixed);
        Ensure(JsonNode.DeepEquals(stored, Kept), $"the ordered range on the second subscription reads back as {ReprJson(stored)}");
    }

    private static string ReplaceFirst(string text, string old, string replacement)
    {
        var at = text.IndexOf(old, StringComparison.Ordinal);
        return at < 0 ? text : string.Concat(text.AsSpan(0, at), replacement, text.AsSpan(at + old.Length));
    }

    private static async Task<List<string>> SubscriptionArns(FidelityContext ctx, string topic)
    {
        var arns = new List<string>();
        await foreach (var page in ctx.Sns.Paginators.ListSubscriptionsByTopic(new ListSubscriptionsByTopicRequest { TopicArn = topic }).Responses)
        {
            arns.AddRange((page.Subscriptions ?? []).Select(s => s.SubscriptionArn));
        }

        return arns.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Poll the topic's subscription listing until it equals <paramref name="expected"/>; fail when it never does.</summary>
    private static async Task ListingSettlesOn(FidelityContext ctx, string topic, List<string> expected, double budgetS = 30.0)
    {
        var wanted = expected.Order(StringComparer.Ordinal).ToList();
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var listed = await SubscriptionArns(ctx, topic);
            if (listed.SequenceEqual(wanted))
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"the topic lists {listed.Count} subscription(s) after {budgetS}s, expected exactly {expected.Count}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
