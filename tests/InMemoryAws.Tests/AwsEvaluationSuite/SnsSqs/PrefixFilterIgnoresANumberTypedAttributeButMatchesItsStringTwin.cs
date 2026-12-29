// Translated from behavioral/sns__sqs/check_prefix_filter_ignores_a_number_typed_attribute_but_matches_its_string_twin.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.prefix-filter-ignores-a-number-typed-attribute-but-matches-its-string-twin</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrefixFilterIgnoresANumberTypedAttributeButMatchesItsStringTwin
{
    private const string Check = "prefix-filter-ignores-a-number-typed-attribute-but-matches-its-string-twin";

    private const string Policy = """{"code": [{"prefix": "12"}]}""";

    // (DataType, StringValue) -> whether the prefix policy admits it.
    private static readonly (string DataType, string Value, bool Admitted)[] Sends =
    [
        ("String", "1234", true),
        ("String", "12", true),
        ("String.Array", """["9", "120"]""", true),
        ("String", "0123", false),
        ("Number", "1234", false),
        ("Number", "12", false),
    ];

    /// <summary>
    /// <c>{"prefix": "12"}</c> admits String 1234, String 12 and a String.Array holding 120, and
    /// withholds Number 1234 and Number 12: string operators compare String-typed attributes only.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/string-value-matching.html
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.prefix-filter-ignores-a-number-typed-attribute-but-matches-its-string-twin")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicArn = await MarkedTopic(ctx, "sim2real-xsvc-pnum-", Check);
        var (keptUrl, keptArn) = await MarkedQueue(ctx, topicArn, "pfx", Check);
        var (allUrl, allArn) = await MarkedQueue(ctx, topicArn, "all", Check);
        var sub = await MarkedSubscription(ctx, topicArn, keptArn, extra: ("FilterPolicy", Policy));
        await MarkedSubscription(ctx, topicArn, allArn);

        var stored = await SubscriptionAttributes(ctx, sub);
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), JsonNode.Parse(Policy)),
            $"the subscription holds FilterPolicy {Py.Repr(stored["FilterPolicy"])}, expected {ReprJson(JsonNode.Parse(Policy))}");

        await UntilProbeArrives(ctx, keptUrl, "live", probe => Publish(ctx, topicArn, probe, "String", "12-live"),
            "the filtered subscription never delivered an admitted value");

        var labels = Sends.ToDictionary(_ => FidelityContext.UniqueName("p-"), s => s);
        var admitted = labels.Where(l => l.Value.Admitted).Select(l => l.Key).ToHashSet();
        var began = FidelityTime.StartNew();
        foreach (var (marker, (dataType, value, _)) in labels)
        {
            await Publish(ctx, topicArn, marker, dataType, value);
        }

        var (gotAll, gotKept) = await MarkersOnBoth(ctx, began, allUrl, keptUrl, labels.Keys, admitted, (all, kept) =>
            $"after 120 s the unfiltered queue held {all.Count}/{labels.Count} and the " +
            $"filtered queue {kept.Intersect(admitted).Count()}/{admitted.Count} admitted markers");

        var delivered = Sorted(gotKept.Select(m => (labels[m].DataType, labels[m].Value)));
        var expected = Sorted(Sends.Where(s => s.Admitted).Select(s => (s.DataType, s.Value)));
        Ensure(delivered.SequenceEqual(expected),
            $"the prefix policy delivered {Py.Repr(delivered)}; expected exactly {Py.Repr(expected)}");
        Ensure(gotAll.SetEquals(labels.Keys), $"the unfiltered subscription received {gotAll.Count} of {labels.Count} publishes");
    }

    private static async Task Publish(FidelityContext ctx, string topicArn, string body, string dataType, string value) =>
        await ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body,
            MessageAttributes = new() { ["code"] = new() { DataType = dataType, StringValue = value } },
        });

    /// <summary>The pairs as Python's <c>sorted()</c> orders them.</summary>
    private static List<(string DataType, string Value)> Sorted(IEnumerable<(string DataType, string Value)> pairs) =>
        pairs.OrderBy(p => p.DataType, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal).ToList();
}
