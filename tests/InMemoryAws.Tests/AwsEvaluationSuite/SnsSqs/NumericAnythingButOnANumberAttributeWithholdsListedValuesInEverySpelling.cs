// Translated from behavioral/sns__sqs/check_numeric_anything_but_on_a_number_attribute_withholds_listed_values_in_every_spelling.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.numeric-anything-but-on-a-number-attribute-withholds-listed-values-in-every-spelling</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericAnythingButOnANumberAttributeWithholdsListedValuesInEverySpelling
{
    private const string Check = "numeric-anything-but-on-a-number-attribute-withholds-listed-values-in-every-spelling";

    private const string Policy = """{"price": [{"anything-but": [100, 500]}]}""";

    // label -> the Number attribute value published, or null for a publish without the attribute.
    private static readonly (string Label, string? Value)[] Cases =
    [
        ("just-above", "101"),
        ("fraction-above", "100.1"),
        ("listed", "100"),
        ("listed-exponent", "5e2"),
        ("listed-trailing-zero", "500.0"),
        ("no-price", null),
    ];

    private static readonly HashSet<string> Passes = ["just-above", "fraction-above"];

    /// <summary>
    /// <c>anything-but [100, 500]</c> on a Number attribute delivers 101 and 100.1 but withholds 100,
    /// 5e2 and 500.0, matching by numeric value rather than text, and a publish lacking the key.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.numeric-anything-but-on-a-number-attribute-withholds-listed-values-in-every-spelling")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-nab-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-nab-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-nab-c-", Check, topicArn);

        var filteredSub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = filteredSub })).Attributes;
        var storedPolicy = stored.GetValueOrDefault("FilterPolicy");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(storedPolicy ?? "null"), JsonNode.Parse(Policy)),
            $"stored FilterPolicy {Py.Repr(storedPolicy)}, expected {ReprJson(JsonNode.Parse(Policy))}");

        foreach (var (label, value) in Cases)
        {
            var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["case"] = new() { DataType = "String", StringValue = label } };
            if (value is not null)
            {
                attrs["price"] = new SnsMessageAttributeValue { DataType = "Number", StringValue = value };
            }

            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
        }

        var all = Cases.Select(c => c.Label).ToHashSet();
        var (latency, controlSeen) = await CollectLabels(ctx, controlUrl, all);
        Ensure(SortedSet(controlSeen).SequenceEqual(SortedSet(all)),
            $"the unfiltered subscription received {Py.Repr(SortedSet(controlSeen))}, expected every case");

        var (_, filteredSeen) = await CollectLabels(ctx, filteredUrl, Passes);
        filteredSeen.AddRange(await AbsentFor(ctx, filteredUrl, latency));
        Ensure(SortedSet(filteredSeen).SequenceEqual(SortedSet(Passes)),
            $"anything-but [100, 500] subscription received {Py.Repr(SortedSet(filteredSeen))}, " +
            $"expected exactly {Py.Repr(SortedSet(Passes))}");
    }
}
