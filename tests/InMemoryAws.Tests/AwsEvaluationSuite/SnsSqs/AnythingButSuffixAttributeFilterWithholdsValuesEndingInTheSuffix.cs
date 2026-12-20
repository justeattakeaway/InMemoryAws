// Translated from behavioral/sns__sqs/check_anything_but_suffix_attribute_filter_withholds_values_ending_in_the_suffix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.anything-but-suffix-attribute-filter-withholds-values-ending-in-the-suffix</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButSuffixAttributeFilterWithholdsValuesEndingInTheSuffix
{
    private const string Check = "anything-but-suffix-attribute-filter-withholds-values-ending-in-the-suffix";

    private const string Policy = """{"sport": [{"anything-but": {"suffix": "ball"}}]}""";

    // label -> (value of the `sport` String attribute, or null to omit it; must the filter deliver it)
    private static readonly (string Label, string? Sport, bool Delivered)[] Cases =
    [
        ("hockey", "hockey", true),
        ("upper-case", "BASEBALL", true),
        ("inner-match", "balloon", true),
        ("baseball", "baseball", false),
        ("bare-suffix", "ball", false),
        ("no-attribute", null, false),
    ];

    /// <summary>
    /// An attribute policy <c>anything-but {suffix: "ball"}</c> withholds values ending in <c>ball</c>, the
    /// bare suffix included, and a publish without the attribute; it delivers other casings and
    /// values holding <c>ball</c> elsewhere, while an unfiltered subscription receives every publish.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.anything-but-suffix-attribute-filter-withholds-values-ending-in-the-suffix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-abs-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-abs-f-", Check, topicArn);
        var (everyUrl, everyArn) = await CreateQueue(ctx, "sim2real-xsvc-abs-a-", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy });
        await Subscribe(ctx, topicArn, everyArn, new() { ["RawMessageDelivery"] = "true" });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), JsonNode.Parse(Policy)),
            $"the subscription stored FilterPolicy {Py.Repr(stored["FilterPolicy"])}, expected {ReprJson(JsonNode.Parse(Policy))}");

        await UntilLive(ctx, filteredUrl, attempt => Publish(sns, topicArn, $"warm-{attempt}", "cricket"));

        var start = FidelityTime.StartNew();
        foreach (var (label, sport, _) in Cases)
        {
            await Publish(sns, topicArn, label, sport);
        }

        var labels = Cases.Select(c => c.Label).ToList();
        var (every, filtered) = await EveryAndFiltered(ctx, start, everyUrl, filteredUrl, labels);

        var want = Cases.Where(c => c.Delivered).Select(c => c.Label).ToHashSet();
        Ensure(every.SetEquals(labels), $"the unfiltered queue received {Py.Repr(SortedSet(every))}");
        Ensure(filtered.SetEquals(want),
            $"anything-but suffix delivered {Py.Repr(SortedSet(filtered))}; expected exactly {Py.Repr(SortedSet(want))}");
    }

    private static async Task Publish(IAmazonSimpleNotificationService sns, string topicArn, string label, string? sport)
    {
        var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["label"] = new() { DataType = "String", StringValue = label } };
        if (sport is not null)
        {
            attrs["sport"] = new SnsMessageAttributeValue { DataType = "String", StringValue = sport };
        }

        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
    }
}
