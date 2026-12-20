// Translated from behavioral/sns/check_message_body_filter_nesting_level_multiplies_combinations_past_150_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.message-body-filter-nesting-level-multiplies-combinations-past-150-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyFilterNestingLevelMultipliesCombinationsPast150Rejected
{
    private const string Check = "message-body-filter-nesting-level-multiplies-combinations-past-150-rejected";

    /// <summary>
    /// Under FilterPolicyScope=MessageBody a leaf's nesting level multiplies its value count: 50 values
    /// three levels deep (150) are stored, 51 (153) refused, while 51 values at the top level are stored.
    /// </summary>
    [Test]
    [DisplayName("sns.message-body-filter-nesting-level-multiplies-combinations-past-150-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var (_, queueArn) = await CreateQueue(ctx, "sim2real-behav-snsnest-", Check);
        var topic = await CreateTopic(ctx, "sim2real-behav-snsnest-", Check);

        var atLimit = Deep(50);
        var sub = await Subscribe(ctx, topic, queueArn, new()
        {
            ["FilterPolicyScope"] = "MessageBody", ["FilterPolicy"] = PyDumps(atLimit),
        });
        Ensure(JsonNode.DeepEquals(await StoredFilterPolicy(ctx, sub), atLimit), "50 values three levels deep (150 combinations) must be stored");

        var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = PyDumps(Deep(51)),
        }));
        (string?, string?) expected = ("InvalidParameter", "Invalid parameter: FilterPolicy: Filter policy is too complex");
        Ensure(got == expected, $"51 values three levels deep: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        Ensure(JsonNode.DeepEquals(await StoredFilterPolicy(ctx, sub), atLimit), "the refused update replaced the stored policy");

        var flat = new JsonObject { ["sku"] = Values(51) };
        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = PyDumps(flat),
        });
        Ensure(JsonNode.DeepEquals(await StoredFilterPolicy(ctx, sub), flat), "the same 51 values at the top level (51 combinations) must be stored");
        var scope = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub }))
            .Attributes.GetValueOrDefault("FilterPolicyScope");
        Ensure(scope == "MessageBody", $"the subscription's scope read back as {Py.Repr(scope)}, not 'MessageBody'");
    }

    private static JsonArray Values(int count)
    {
        var values = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            values.Add($"sku-{i:D3}");
        }

        return values;
    }

    /// <summary>One leaf three levels down holding <paramref name="count"/> values: count x 3 combinations.</summary>
    private static JsonObject Deep(int count) =>
        new() { ["order"] = new JsonObject { ["line"] = new JsonObject { ["sku"] = Values(count) } } };
}
