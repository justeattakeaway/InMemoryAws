// Translated from behavioral/sns__sqs/check_anything_but_wildcard_attribute_filter_delivers_only_hosts_outside_the_pattern.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.anything-but-wildcard-attribute-filter-delivers-only-hosts-outside-the-pattern</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButWildcardAttributeFilterDeliversOnlyHostsOutsideThePattern
{
    private const string Check = "anything-but-wildcard-attribute-filter-delivers-only-hosts-outside-the-pattern";

    private const string Policy = """{"host": [{"anything-but": {"wildcard": "*.example.com"}}]}""";

    // label -> (value of the `host` String attribute, or null to omit it; must the filter deliver it)
    private static readonly (string Label, string? Host, bool Delivered)[] Cases =
    [
        ("one-label", "api.example.com", false),
        ("two-labels", "a.b.example.com", false),
        ("empty-star", ".example.com", false),
        ("apex", "example.com", true),
        ("other-tld", "api.example.org", true),
        ("longer", "api.example.com.au", true),
        ("no-attribute", null, false),
    ];

    /// <summary>
    /// <c>anything-but {wildcard: "*.example.com"}</c> withholds hosts the pattern matches (<c>*</c> may match
    /// nothing) and a publish lacking the attribute; it delivers the apex and hosts the pattern
    /// misses, while an unfiltered subscription on the topic receives every publish.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.anything-but-wildcard-attribute-filter-delivers-only-hosts-outside-the-pattern")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-abw-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-abw-f-", Check, topicArn);
        var (everyUrl, everyArn) = await CreateQueue(ctx, "sim2real-xsvc-abw-a-", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy });
        await Subscribe(ctx, topicArn, everyArn, new() { ["RawMessageDelivery"] = "true" });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), JsonNode.Parse(Policy)),
            $"the subscription stored FilterPolicy {Py.Repr(stored["FilterPolicy"])}, expected {ReprJson(JsonNode.Parse(Policy))}");

        await UntilLive(ctx, filteredUrl, attempt => Publish(sns, topicArn, $"warm-{attempt}", "api.example.net"));

        var start = FidelityTime.StartNew();
        foreach (var (label, host, _) in Cases)
        {
            await Publish(sns, topicArn, label, host);
        }

        var labels = Cases.Select(c => c.Label).ToList();
        var (every, filtered) = await EveryAndFiltered(ctx, start, everyUrl, filteredUrl, labels);

        var want = Cases.Where(c => c.Delivered).Select(c => c.Label).ToHashSet();
        Ensure(every.SetEquals(labels), $"the unfiltered queue received {Py.Repr(SortedSet(every))}");
        Ensure(filtered.SetEquals(want),
            $"anything-but wildcard delivered {Py.Repr(SortedSet(filtered))}; expected exactly {Py.Repr(SortedSet(want))}");
    }

    private static Task Publish(IAmazonSimpleNotificationService sns, string topicArn, string label, string? host)
    {
        var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["label"] = new() { DataType = "String", StringValue = label } };
        if (host is not null)
        {
            attrs["host"] = new SnsMessageAttributeValue { DataType = "String", StringValue = host };
        }

        return sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
    }
}
