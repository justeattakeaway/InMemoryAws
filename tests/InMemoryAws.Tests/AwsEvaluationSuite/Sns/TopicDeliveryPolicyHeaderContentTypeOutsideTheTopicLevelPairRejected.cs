// Translated from behavioral/sns/check_topic_delivery_policy_header_content_type_outside_the_topic_level_pair_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsTopicDeliveryPolicyReads;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-delivery-policy-header-content-type-outside-the-topic-level-pair-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicDeliveryPolicyHeaderContentTypeOutsideTheTopicLevelPairRejected
{
    private const string Check = "topic-delivery-policy-header-content-type-outside-the-topic-level-pair-rejected";

    /// <summary>
    /// A topic-level delivery policy accepts only application/json or text/plain as its
    /// headerContentType: text/html is refused with InvalidParameter and the stored value is kept.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
    /// </summary>
    [Test]
    [DisplayName("sns.topic-delivery-policy-header-content-type-outside-the-topic-level-pair-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var arn = await TopicNamed(ctx, FidelityContext.UniqueName("sim2real-sns-ctype-"), Check, gone: []);

        await SetDeliveryPolicy(ctx, arn, RequestPolicy("application/json"));
        await Settle(ctx, arn, "DeliveryPolicy", "application/json");

        var (code, message) = await RefusedOr("the topic accepted a request policy it must refuse",
            () => SetDeliveryPolicy(ctx, arn, RequestPolicy("text/html")));
        Ensure(code == "InvalidParameter", $"text/html at topic level was refused as {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(message ==
            "Invalid parameter: DeliveryPolicy: http.defaultRequestPolicy: Content-Type set at the " +
            "Topic DeliveryPolicy level can only be application/json or text/plain.",
            $"unexpected message for headerContentType text/html: {Py.Repr(message)}");

        var kept = ReprJson(await HttpPolicyMember(ctx, arn, "DeliveryPolicy", "defaultRequestPolicy", "headerContentType"));
        Ensure(kept == "'application/json'", $"the refused content type replaced the stored one: {kept}");

        await SetDeliveryPolicy(ctx, arn, RequestPolicy("text/plain"));
        await Settle(ctx, arn, "EffectiveDeliveryPolicy", "text/plain");
    }

    /// <summary>Topic delivery policy JSON naming <paramref name="contentType"/> as the HTTP/S notification header.</summary>
    private static string RequestPolicy(string contentType) =>
        "{\"http\": {\"defaultHealthyRetryPolicy\": {\"minDelayTarget\": 3, \"maxDelayTarget\": 9, \"numRetries\": 3}, " +
        $"\"defaultRequestPolicy\": {{\"headerContentType\": \"{contentType}\"}}}}}}";

    /// <summary>Re-read the topic until <paramref name="attribute"/> names <paramref name="want"/> as its headerContentType.</summary>
    private static Task Settle(FidelityContext ctx, string arn, string attribute, string want) =>
        AwaitHttpPolicyMember(ctx, arn, attribute, "defaultRequestPolicy", "headerContentType", want,
            value => $"{attribute} headerContentType is {value}, expected {Py.Repr(want)}");
}
