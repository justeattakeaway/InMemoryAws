// Translated from behavioral/sns__sqs/check_message_body_numeric_range_filter_honours_both_bounds_and_exponent_form.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-numeric-range-filter-honours-both-bounds-and-exponent-form</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyNumericRangeFilterHonoursBothBoundsAndExponentForm
{
    private const string Tag = "sns-body-numeric";

    // label -> raw JSON body, written by hand so the number keeps the exact form it is sent in.
    private static readonly (string Label, string Body)[] Bodies =
    [
        ("low_edge", "{\"label\": \"low_edge\", \"order\": {\"weight\": 0}}"),
        ("just_above", "{\"label\": \"just_above\", \"order\": {\"weight\": 0.25}}"),
        ("high_edge", "{\"label\": \"high_edge\", \"order\": {\"weight\": 40}}"),
        ("exponent", "{\"label\": \"exponent\", \"order\": {\"weight\": 4e1}}"),
        ("past_high", "{\"label\": \"past_high\", \"order\": {\"weight\": 40.5}}"),
        ("negative", "{\"label\": \"negative\", \"order\": {\"weight\": -3}}"),
        ("quoted", "{\"label\": \"quoted\", \"order\": {\"weight\": \"20\"}}"),
    ];

    private static readonly HashSet<string> InRange = ["just_above", "high_edge", "exponent"];

    /// <summary>
    /// A MessageBody <c>numeric</c> range <c>&gt; 0, &lt;= 40</c> delivers the upper bound in plain and exponent
    /// form and a fraction above zero, and withholds zero, a value past 40, a negative and a quoted
    /// number string.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-numeric-range-filter-honours-both-bounds-and-exponent-form")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-numrng-", Tag);
        var (allUrl, allArn) = await CreateQueue(ctx, "sim2real-xsvc-numall-", Tag, topicArn);
        var (rangeUrl, rangeArn) = await CreateQueue(ctx, "sim2real-xsvc-numflt-", Tag, topicArn);

        await Subscribe(ctx, topicArn, allArn, new() { ["RawMessageDelivery"] = "true" });
        var policy = new JsonObject
        {
            ["order"] = new JsonObject { ["weight"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray(">", 0, "<=", 40) }) },
        };
        var rangeSub = await Subscribe(ctx, topicArn, rangeArn, new()
        {
            ["RawMessageDelivery"] = "true", ["FilterPolicyScope"] = "MessageBody", ["FilterPolicy"] = policy.ToJsonString(),
        });

        var stored = JsonNode.Parse((await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = rangeSub }))
            .Attributes["FilterPolicy"]);
        Ensure(JsonNode.DeepEquals(stored, policy),
            $"the stored FilterPolicy reads {ReprJson(stored)}, expected {ReprJson(policy)}");

        var started = FidelityTime.StartNew();
        foreach (var (_, body) in Bodies)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body });
        }

        // The unfiltered queue is the barrier for the filtered one.
        var delivered = await BarrierDeliveries(ctx, started, topicArn, allUrl, rangeUrl, Bodies.Select(b => b.Label).ToList(), InRange,
            "range", "{\"label\": \"closer\", \"order\": {\"weight\": 7}}", "the range queue never received the trailing publish with weight 7");

        Ensure(delivered.SetEquals(InRange),
            $"a (0, 40] body filter delivered {Py.Repr(SortedSet(delivered))}; expected exactly {Py.Repr(SortedSet(InRange))}");
    }
}
