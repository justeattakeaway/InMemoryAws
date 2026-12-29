// Translated from behavioral/sns/check_topic_throttle_policy_zero_receives_per_second_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsTopicDeliveryPolicyReads;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-throttle-policy-zero-receives-per-second-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicThrottlePolicyZeroReceivesPerSecondRejected
{
    private const string Check = "topic-throttle-policy-zero-receives-per-second-rejected";

    /// <summary>
    /// A topic throttle policy with maxReceivesPerSecond 0 is refused with InvalidParameter and
    /// the stored rate is kept; the documented minimum of 1 is accepted.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
    /// </summary>
    [Test]
    [DisplayName("sns.topic-throttle-policy-zero-receives-per-second-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var arn = await TopicNamed(ctx, FidelityContext.UniqueName("sim2real-sns-throttle-"), Check, gone: []);

        await SetDeliveryPolicy(ctx, arn, WithRate(1));
        await WaitRate(ctx, arn, "DeliveryPolicy", 1);
        await WaitRate(ctx, arn, "EffectiveDeliveryPolicy", 1);

        var (code, message) = await RefusedOr("a throttle policy that must be refused was accepted",
            () => SetDeliveryPolicy(ctx, arn, WithRate(0)));
        Ensure((code, message) == (
            "InvalidParameter",
            "Invalid parameter: DeliveryPolicy: http.defaultThrottlePolicy.maxReceivesPerSecond must be " +
            ">= 1"),
            $"maxReceivesPerSecond 0 was refused as {Py.Repr(code)}: {Py.Repr(message)}");

        var kept = (await Throttle(ctx, arn, "DeliveryPolicy"), await Throttle(ctx, arn, "EffectiveDeliveryPolicy"));
        Ensure(kept == ("1", "1"), $"the refused rate changed the topic's throttle policy: ({kept.Item1}, {kept.Item2})");

        await SetDeliveryPolicy(ctx, arn, WithRate(7));
        await WaitRate(ctx, arn, "EffectiveDeliveryPolicy", 7);
    }

    /// <summary>Topic delivery policy JSON that throttles HTTP/S deliveries to <paramref name="rate"/> per second.</summary>
    private static string WithRate(int rate) =>
        "{\"http\": {\"defaultHealthyRetryPolicy\": {\"minDelayTarget\": 5, \"maxDelayTarget\": 5, \"numRetries\": 2}, " +
        $"\"defaultThrottlePolicy\": {{\"maxReceivesPerSecond\": {rate}}}}}}}";

    private static async Task<string> Throttle(FidelityContext ctx, string arn, string attribute) =>
        ReprJson(await HttpPolicyMember(ctx, arn, attribute, "defaultThrottlePolicy", "maxReceivesPerSecond"));

    private static Task WaitRate(FidelityContext ctx, string arn, string attribute, int rate) =>
        AwaitHttpPolicyMember(ctx, arn, attribute, "defaultThrottlePolicy", "maxReceivesPerSecond", rate,
            got => $"{attribute} maxReceivesPerSecond read {got}, expected {rate}");
}
