// Translated from behavioral/sns__sqs/check_numeric_attribute_bound_given_as_a_string_is_rejected_and_one_past_a_billion_filters_by_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.numeric-attribute-bound-given-as-a-string-is-rejected-and-one-past-a-billion-filters-by-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericAttributeBoundGivenAsAStringIsRejectedAndOnePastABillionFiltersByValue
{
    private const string Check = "numeric-attribute-bound-given-as-a-string-is-rejected-and-one-past-a-billion-filters-by-value";

    // json.dumps(_REFUSED, separators=(",", ":"))
    private const string Refused = """{"amount":[{"numeric":[">","1000000001","<=",1000000003]}]}""";

    private const string PastBillion = """{"amount": [{"numeric": [">", 1000000001, "<=", 1000000003]}]}""";

    // label -> the Number attribute value published.
    private static readonly (string Label, string Value)[] Cases =
    [
        ("just-above-lower", "1000000002"),
        ("just-above-lower-exponent", "1.000000002e9"),
        ("at-upper", "1000000003"),
        ("at-lower", "1000000001"),
        ("above-upper", "1000000004"),
        ("the-billion", "1000000000"),
    ];

    private static readonly HashSet<string> Passes = ["just-above-lower", "just-above-lower-exponent", "at-upper"];

    /// <summary>
    /// Subscribe refuses a numeric filter whose bound is a quoted string and creates nothing; the
    /// same bound as a number, past 1e9, is accepted and matches by value, exponent form included.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.numeric-attribute-bound-given-as-a-string-is-rejected-and-one-past-a-billion-filters-by-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-nbil-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-nbil-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-nbil-c-", Check, topicArn);

        var (code, message) = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = filteredArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Refused },
        }));
        Ensure(code == "InvalidParameter", $"a quoted numeric bound was refused with {Py.Repr(code)}: {Py.Repr(message)}");
        // The parser quotes the policy back and names the 1-based column of the bound's first digit.
        var column = Refused.IndexOf("\"1000000001\"", StringComparison.Ordinal) + 2;
        var expectedMessage =
            "Invalid parameter: Attributes Reason: FilterPolicy: Value of > must be numeric\n" +
            $" at [Source: (String)\"{Refused}\"; line: 1, column: {column}]";
        Ensure(message == expectedMessage, $"refusal message {Py.Repr(message)}, expected {Py.Repr(expectedMessage)}");
        Ensure((await ByTopic(ctx, topicArn)).Count == 0, "the refused Subscribe left a subscription on the topic");

        var filteredSub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = PastBillion });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = filteredSub })).Attributes;
        var storedPolicy = stored.GetValueOrDefault("FilterPolicy");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(storedPolicy ?? "null"), JsonNode.Parse(PastBillion)),
            $"stored FilterPolicy {Py.Repr(storedPolicy)}, expected {ReprJson(JsonNode.Parse(PastBillion))}");

        foreach (var (label, value) in Cases)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = label,
                MessageAttributes = new()
                {
                    ["case"] = new SnsMessageAttributeValue { DataType = "String", StringValue = label },
                    ["amount"] = new SnsMessageAttributeValue { DataType = "Number", StringValue = value },
                },
            });
        }

        var all = Cases.Select(c => c.Label).ToHashSet();
        var (latency, controlSeen) = await CollectLabels(ctx, controlUrl, all);
        Ensure(SortedSet(controlSeen).SequenceEqual(SortedSet(all)),
            $"the unfiltered subscription received {Py.Repr(SortedSet(controlSeen))}, expected every case");

        var (_, filteredSeen) = await CollectLabels(ctx, filteredUrl, Passes);
        filteredSeen.AddRange(await AbsentFor(ctx, filteredUrl, latency));
        Ensure(SortedSet(filteredSeen).SequenceEqual(SortedSet(Passes)),
            $"numeric (1000000001, 1000000003] subscription received {Py.Repr(SortedSet(filteredSeen))}, " +
            $"expected exactly {Py.Repr(SortedSet(Passes))}");
    }
}
