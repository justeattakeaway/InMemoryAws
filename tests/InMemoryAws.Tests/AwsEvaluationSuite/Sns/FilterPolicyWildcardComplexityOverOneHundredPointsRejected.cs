// Translated from behavioral/sns/check_filter_policy_wildcard_complexity_over_one_hundred_points_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.filter-policy-wildcard-complexity-over-one-hundred-points-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FilterPolicyWildcardComplexityOverOneHundredPointsRejected
{
    private const string Check = "filter-policy-wildcard-complexity-over-one-hundred-points-rejected";

    /// <summary>
    /// Wildcard complexity (per field: summed pattern points x pattern count) is capped at 100 across
    /// the policy: 10x10 and 7x7+7x7 are stored, 11x11 and 7x7+8x8 are refused, the stored policy kept.
    /// </summary>
    [Test]
    [DisplayName("sns.filter-policy-wildcard-complexity-over-one-hundred-points-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var (_, queueArn) = await CreateQueue(ctx, "sim2real-behav-snswcx-", Check);
        var topic = await CreateTopic(ctx, "sim2real-behav-snswcx-", Check);

        var oneFieldAt = Globs(("a", 10));
        var sub = await Subscribe(ctx, topic, queueArn, new() { ["FilterPolicy"] = PyDumps(oneFieldAt) });
        Ensure(JsonNode.DeepEquals(await StoredFilterPolicy(ctx, sub), oneFieldAt), "ten single-wildcard patterns (100 points) must be stored");

        (string?, string?) expected = ("InvalidParameter", "Invalid parameter: Wildcard complexity too high");
        foreach (var (label, over) in new[] { ("11 patterns on one field", Globs(("a", 11))), ("7 and 8 patterns on two fields", Globs(("a", 7), ("b", 8))) })
        {
            var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
            {
                SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = PyDumps(over),
            }));
            Ensure(got == expected, $"{label}: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
            Ensure(JsonNode.DeepEquals(await StoredFilterPolicy(ctx, sub), oneFieldAt), $"{label}: the refused update replaced the stored policy");
        }

        var twoFieldsAt = Globs(("a", 7), ("b", 7));
        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = PyDumps(twoFieldsAt),
        });
        Ensure(JsonNode.DeepEquals(await StoredFilterPolicy(ctx, sub), twoFieldsAt), "7 and 7 patterns on two fields (98 points) must be stored");
    }

    /// <summary><c>_globs</c> per field, merged: <c>count</c> single-wildcard patterns on each attribute.</summary>
    private static JsonObject Globs(params (string Field, int Count)[] fields)
    {
        var policy = new JsonObject();
        foreach (var (field, count) in fields)
        {
            var patterns = new JsonArray();
            for (var i = 0; i < count; i++)
            {
                patterns.Add(new JsonObject { ["wildcard"] = $"{field}{i}-*" });
            }

            policy[field] = patterns;
        }

        return policy;
    }
}
