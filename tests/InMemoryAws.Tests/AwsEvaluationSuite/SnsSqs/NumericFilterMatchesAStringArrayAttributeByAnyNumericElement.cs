// Translated from behavioral/sns__sqs/check_numeric_filter_matches_a_string_array_attribute_by_any_numeric_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.numeric-filter-matches-a-string-array-attribute-by-any-numeric-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericFilterMatchesAStringArrayAttributeByAnyNumericElement
{
    private const string Check = "numeric-filter-matches-a-string-array-attribute-by-any-numeric-element";

    private const string Policy = """{"score": [{"numeric": [">=", 10]}]}""";

    // label -> ((DataType, StringValue) of the `score` attribute, or null to omit it; must it deliver)
    private static readonly (string Label, (string DataType, string Value)? Score, bool Delivered)[] Cases =
    [
        ("array-one-above", ("String.Array", "[5, 12]"), true),
        ("array-at-bound", ("String.Array", "[10]"), true),
        ("array-all-below", ("String.Array", "[1, 9.5]"), false),
        ("array-quoted", ("String.Array", """["12", "40"]"""), false),
        ("number-above", ("Number", "12"), true),
        ("number-below", ("Number", "9"), false),
        ("no-attribute", null, false),
    ];

    /// <summary>
    /// A policy <c>numeric [">=", 10]</c> delivers a String.Array attribute when any numeric element
    /// meets the bound and withholds arrays whose numbers all fall short or that hold only quoted
    /// strings, as it does for Number attributes; an unfiltered subscription receives every publish.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.numeric-filter-matches-a-string-array-attribute-by-any-numeric-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-nsa-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-nsa-f-", Check, topicArn);
        var (everyUrl, everyArn) = await CreateQueue(ctx, "sim2real-xsvc-nsa-a-", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy });
        await Subscribe(ctx, topicArn, everyArn, new() { ["RawMessageDelivery"] = "true" });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), JsonNode.Parse(Policy)),
            $"the subscription stored FilterPolicy {Py.Repr(stored["FilterPolicy"])}, expected {ReprJson(JsonNode.Parse(Policy))}");

        await UntilLive(ctx, filteredUrl, attempt => Publish(sns, topicArn, $"warm-{attempt}", ("Number", "50")));

        var start = FidelityTime.StartNew();
        foreach (var (label, score, _) in Cases)
        {
            await Publish(sns, topicArn, label, score);
        }

        var labels = Cases.Select(c => c.Label).ToList();
        var (every, filtered) = await EveryAndFiltered(ctx, start, everyUrl, filteredUrl, labels);

        var want = Cases.Where(c => c.Delivered).Select(c => c.Label).ToHashSet();
        Ensure(every.SetEquals(labels), $"the unfiltered queue received {Py.Repr(SortedSet(every))}");
        Ensure(filtered.SetEquals(want),
            $"numeric >= 10 delivered {Py.Repr(SortedSet(filtered))}; expected exactly {Py.Repr(SortedSet(want))}");
    }

    private static Task Publish(IAmazonSimpleNotificationService sns, string topicArn, string label, (string DataType, string Value)? score)
    {
        var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["label"] = new() { DataType = "String", StringValue = label } };
        if (score is { } s)
        {
            attrs["score"] = new SnsMessageAttributeValue { DataType = s.DataType, StringValue = s.Value };
        }

        return sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
    }
}
