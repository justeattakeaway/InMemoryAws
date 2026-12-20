// Translated from behavioral/sns/check_wildcard_complexity_over_100_points_across_fields_rejected_and_exactly_100_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.wildcard-complexity-over-100-points-across-fields-rejected-and-exactly-100-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardComplexityOver100PointsAcrossFieldsRejectedAndExactly100Accepted
{
    private const string Check = "wildcard-complexity-over-100-points-across-fields-rejected-and-exactly-100-accepted";

    // Field complexity is (sum of pattern points) x (number of patterns), summed over fields.
    private static readonly JsonObject At100 = new() { ["region"] = Singles("r", 10) };

    private static readonly JsonObject OneField121 = new() { ["region"] = Singles("r", 11) };

    private static readonly JsonObject TwoFields101 = new() { ["region"] = Singles("r", 10), ["zone"] = Singles("z", 1) };

    // Two wildcards in a pattern score 3 points each: four such patterns are (4 x 6) x 4 = 96.
    private static readonly JsonObject Multi96 = new()
    {
        ["region"] = new JsonArray(Enumerable.Range(0, 4).Select(i => (JsonNode?)new JsonObject { ["wildcard"] = $"m{i}-*-*" }).ToArray()),
    };

    /// <summary>
    /// Wildcard complexity is summed across a policy's fields and capped at 100 points: 121 in
    /// one field and 100 + 1 over two fields are refused, while 96 and exactly 100 are accepted.
    /// </summary>
    [Test]
    [DisplayName("sns.wildcard-complexity-over-100-points-across-fields-rejected-and-exactly-100-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-wcx-t-", Check);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-wcx-q-", Check, topicArn);

        var subArn = await Subscribe(ctx, topicArn, queueArn, new() { ["FilterPolicy"] = PyDumps(Multi96) });

        Task<JsonNode?> Held() => StoredFilterPolicy(ctx, subArn);

        var held = await Held();
        Ensure(JsonNode.DeepEquals(held, Multi96), $"the 96-point policy read back as {ReprJson(held)}");

        (string?, string?) expected = ("InvalidParameter", "Invalid parameter: Wildcard complexity too high");
        foreach (var (label, policy) in new[] { ("121 points in one field", OneField121), ("100 + 1 points over two fields", TwoFields101) })
        {
            var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
            {
                SubscriptionArn = subArn, AttributeName = "FilterPolicy", AttributeValue = PyDumps(policy),
            }));
            Ensure(got == expected, $"{label}: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
            held = await Held();
            Ensure(JsonNode.DeepEquals(held, Multi96), $"after refusing {label} the policy reads {ReprJson(held)}");
        }

        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = subArn, AttributeName = "FilterPolicy", AttributeValue = PyDumps(At100),
        });
        held = await Held();
        Ensure(JsonNode.DeepEquals(held, At100), $"the 100-point policy read back as {ReprJson(held)}");

        (string Text, string Value)[] cases = [("hit", "r7-west"), ("miss-multi", "m2-a-b"), ("miss", "q7-west")];
        foreach (var (text, value) in cases)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = text, MessageAttributes = new() { ["region"] = StringAttribute(value) },
            });
        }

        var seen = new List<string>();
        var started = FidelityTime.StartNew();
        while (!seen.Contains("hit") && started.Elapsed < TimeSpan.FromSeconds(60))
        {
            seen.AddRange(await EnvelopeMessages(ctx, url));
        }

        Ensure(seen.Contains("hit"), $"the value the 100-point policy admits never arrived; saw {Py.Repr(seen)}");
        // The withheld messages share the delivered one's path: hold for three times its latency.
        var latency = started.Elapsed.TotalSeconds;
        var settle = FidelityTime.StartNew();
        while (settle.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            seen.AddRange(await EnvelopeMessages(ctx, url));
        }

        Ensure(seen.Order(StringComparer.Ordinal).SequenceEqual(["hit"]),
            $"only the value the 100-point policy admits may arrive; the queue got {Py.Repr(seen)}");
        await AssertEnvelopeQueueDrained(ctx, url, "after the 100-point window");
    }

    /// <summary><paramref name="n"/> one-wildcard patterns: 1 point each, so a field of them scores n * n.</summary>
    private static JsonArray Singles(string stem, int n) =>
        new(Enumerable.Range(0, n).Select(i => (JsonNode?)new JsonObject { ["wildcard"] = $"{stem}{i}-*" }).ToArray());
}
