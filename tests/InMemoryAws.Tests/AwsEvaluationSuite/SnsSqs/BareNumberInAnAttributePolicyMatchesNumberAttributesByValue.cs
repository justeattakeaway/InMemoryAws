// Translated from behavioral/sns__sqs/check_bare_number_in_an_attribute_policy_matches_number_attributes_by_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.bare-number-in-an-attribute-policy-matches-number-attributes-by-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class BareNumberInAnAttributePolicyMatchesNumberAttributesByValue
{
    private const string Check = "bare-number-in-an-attribute-policy-matches-number-attributes-by-value";

    private const string Policy = """{"qty": [100]}""";

    // (DataType, StringValue) -> whether the policy admits it.
    private static readonly (string DataType, string Value, bool Admitted)[] Publishes =
    [
        ("Number", "100", true),
        ("Number", "1e2", true),
        ("Number", "100.0", true),
        ("Number", "101", false),
        ("String", "100", false),
    ];

    /// <summary>
    /// <c>{"qty": [100]}</c> delivers Number attributes written 100, 1e2 and 100.0 and withholds
    /// Number 101 and String "100": an unquoted policy value matches Number attributes by value.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/numeric-value-matching.html
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.bare-number-in-an-attribute-policy-matches-number-attributes-by-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicArn = await MarkedTopic(ctx, "sim2real-xsvc-barenum-", Check);
        var (numUrl, numArn) = await MarkedQueue(ctx, topicArn, "num", Check);
        var (anyUrl, anyArn) = await MarkedQueue(ctx, topicArn, "any", Check);
        var sub = await MarkedSubscription(ctx, topicArn, numArn, extra: ("FilterPolicy", Policy));
        await MarkedSubscription(ctx, topicArn, anyArn);

        var kept = JsonNode.Parse((await SubscriptionAttributes(ctx, sub))["FilterPolicy"]);
        Ensure(JsonNode.DeepEquals(kept, JsonNode.Parse(Policy)),
            $"the subscription holds FilterPolicy {ReprJson(kept)}, expected {ReprJson(JsonNode.Parse(Policy))}");

        await UntilProbeArrives(ctx, numUrl, "arm", probe => Publish(ctx, topicArn, probe, "Number", "100"),
            "the numeric-literal subscription never delivered Number 100");

        var sent = Publishes.ToDictionary(_ => FidelityContext.UniqueName("q-"), p => p);
        var match = sent.Where(s => s.Value.Admitted).Select(s => s.Key).ToHashSet();
        List<(string, string)> Pairs(IEnumerable<string> markers) => Sorted(markers.Select(m => (sent[m].DataType, sent[m].Value)));

        var t0 = FidelityTime.StartNew();
        foreach (var (marker, (dataType, value, _)) in sent)
        {
            await Publish(ctx, topicArn, marker, dataType, value);
        }

        var (anySeen, numSeen) = await MarkersOnBoth(ctx, t0, anyUrl, numUrl, sent.Keys, match, (any, num) =>
            $"after 120 s: unfiltered {any.Count}/{sent.Count}, filtered {Py.Repr(Pairs(num))} of {Py.Repr(Pairs(match))}");

        var got = Pairs(numSeen);
        var want = Sorted(Publishes.Where(p => p.Admitted).Select(p => (p.DataType, p.Value)));
        Ensure(got.SequenceEqual(want), $"the numeric literal 100 delivered {Py.Repr(got)}; expected exactly {Py.Repr(want)}");
        Ensure(anySeen.SetEquals(sent.Keys), $"the unfiltered subscription received {anySeen.Count} of {sent.Count} publishes");
    }

    private static async Task Publish(FidelityContext ctx, string topicArn, string body, string dataType, string value) =>
        await ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body,
            MessageAttributes = new() { ["qty"] = new() { DataType = dataType, StringValue = value } },
        });

    /// <summary>The pairs as Python's <c>sorted()</c> orders them.</summary>
    private static List<(string DataType, string Value)> Sorted(IEnumerable<(string DataType, string Value)> pairs) =>
        pairs.OrderBy(p => p.DataType, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal).ToList();
}
