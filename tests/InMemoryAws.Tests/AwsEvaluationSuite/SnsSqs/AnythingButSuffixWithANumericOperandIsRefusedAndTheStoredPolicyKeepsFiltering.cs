// Translated from behavioral/sns__sqs/check_anything_but_suffix_with_a_numeric_operand_is_refused_and_the_stored_policy_keeps_filtering.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.anything-but-suffix-with-a-numeric-operand-is-refused-and-the-stored-policy-keeps-filtering</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButSuffixWithANumericOperandIsRefusedAndTheStoredPolicyKeepsFiltering
{
    private const string Check = "anything-but-suffix-with-a-numeric-operand-is-refused-and-the-stored-policy-keeps-filtering";

    // The legal neighbour quotes the operand; the refused policy differs only by an unquoted number.
    private const string StringOperand = """{"code": [{"anything-but": {"suffix": "7"}}]}""";

    // json.dumps(_NUMBER_OPERAND, separators=(",", ":"))
    private const string NumberOperand = """{"code":[{"anything-but":{"suffix":7}}]}""";

    // label -> (value of the `code` String attribute; must the stored policy deliver it)
    private static readonly (string Label, string Code, bool Delivered)[] Cases =
        [("ends-in-7", "x-17", false), ("ends-in-8", "x-18", true), ("seven", "7", false)];

    /// <summary>
    /// SetSubscriptionAttributes refuses <c>anything-but {suffix: 7}</c>, whose operand is not a string,
    /// and the subscription keeps its stored <c>anything-but {suffix: "7"}</c> policy, which still
    /// withholds values ending in 7 and delivers the rest.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.anything-but-suffix-with-a-numeric-operand-is-refused-and-the-stored-policy-keeps-filtering")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-abn-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-abn-f-", Check, topicArn);
        var (everyUrl, everyArn) = await CreateQueue(ctx, "sim2real-xsvc-abn-a-", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = StringOperand });
        await Subscribe(ctx, topicArn, everyArn, new() { ["RawMessageDelivery"] = "true" });
        await UntilLive(ctx, filteredUrl, attempt => Publish(sns, topicArn, $"warm-{attempt}", "x-10"));

        var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = NumberOperand,
        }));
        // The parser's 1-based column points just past the unquoted operand.
        var column = NumberOperand.IndexOf(":7}", StringComparison.Ordinal) + 3;
        var wantMsg = "Invalid parameter: FilterPolicy: prefix/suffix match pattern must be a string\n" +
            $" at [Source: (String)\"{NumberOperand}\"; line: 1, column: {column}]";
        Ensure(got == ("InvalidParameter", wantMsg), $"a numeric suffix operand was answered {Py.Repr(got)}");

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), JsonNode.Parse(StringOperand)),
            $"after the refusal the subscription holds FilterPolicy {Py.Repr(stored["FilterPolicy"])}");

        var start = FidelityTime.StartNew();
        foreach (var (label, code, _) in Cases)
        {
            await Publish(sns, topicArn, label, code);
        }

        var labels = Cases.Select(c => c.Label).ToList();
        var (every, filtered) = await EveryAndFiltered(ctx, start, everyUrl, filteredUrl, labels);

        var want = Cases.Where(c => c.Delivered).Select(c => c.Label).ToHashSet();
        Ensure(every.SetEquals(labels), $"the unfiltered queue received {Py.Repr(SortedSet(every))}");
        Ensure(filtered.SetEquals(want),
            $"the stored policy delivered {Py.Repr(SortedSet(filtered))}; expected exactly {Py.Repr(SortedSet(want))}");
    }

    private static Task Publish(IAmazonSimpleNotificationService sns, string topicArn, string label, string code) =>
        sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = label,
            MessageAttributes = new()
            {
                ["label"] = new SnsMessageAttributeValue { DataType = "String", StringValue = label },
                ["code"] = new SnsMessageAttributeValue { DataType = "String", StringValue = code },
            },
        });
}
