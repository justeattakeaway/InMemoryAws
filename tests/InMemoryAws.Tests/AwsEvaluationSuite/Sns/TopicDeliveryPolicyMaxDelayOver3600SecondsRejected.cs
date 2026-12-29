// Translated from behavioral/sns/check_topic_delivery_policy_max_delay_over_3600_seconds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsTopicDeliveryPolicyReads;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-delivery-policy-max-delay-over-3600-seconds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicDeliveryPolicyMaxDelayOver3600SecondsRejected
{
    private const string Check = "topic-delivery-policy-max-delay-over-3600-seconds-rejected";

    private const int CeilingS = 3600;

    /// <summary>
    /// A topic DeliveryPolicy maxDelayTarget of 3601 seconds is refused with InvalidParameter and
    /// the stored policy keeps its prior value; exactly 3600 seconds is accepted.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
    /// </summary>
    [Test]
    [DisplayName("sns.topic-delivery-policy-max-delay-over-3600-seconds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var arn = await TopicNamed(ctx, FidelityContext.UniqueName("sim2real-sns-maxdelay-"), Check, gone: []);

        await SetDeliveryPolicy(ctx, arn, Document(CeilingS));
        await AwaitMaxDelay(ctx, arn, "DeliveryPolicy", CeilingS);
        await AwaitMaxDelay(ctx, arn, "EffectiveDeliveryPolicy", CeilingS);

        const int over = CeilingS + 1;
        var (code, message) = await RefusedOr("SetTopicAttributes accepted a policy it must refuse",
            () => SetDeliveryPolicy(ctx, arn, Document(over)));
        Ensure(code == "InvalidParameter", $"maxDelayTarget {over} was refused with {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(message ==
            "Invalid parameter: DeliveryPolicy: http.defaultHealthyRetryPolicy.maxDelayTarget must be " +
            $"less than or equal to {CeilingS}",
            $"unexpected message for maxDelayTarget {over}: {Py.Repr(message)}");

        var stored = await MaxDelay(ctx, arn, "DeliveryPolicy");
        var effective = await MaxDelay(ctx, arn, "EffectiveDeliveryPolicy");
        Ensure((stored, effective) == ("3600", "3600"),
            $"after the refusal the stored and effective maxDelayTarget read ({stored}, {effective}), " +
            $"expected both to remain {CeilingS}");

        await SetDeliveryPolicy(ctx, arn, Document(CeilingS - 1));
        await AwaitMaxDelay(ctx, arn, "EffectiveDeliveryPolicy", CeilingS - 1);
    }

    /// <summary>A topic HTTP delivery policy with one retry whose backoff tops out at <paramref name="maxDelay"/> seconds.</summary>
    private static string Document(int maxDelay) =>
        $"{{\"http\": {{\"defaultHealthyRetryPolicy\": {{\"minDelayTarget\": 1, \"maxDelayTarget\": {maxDelay}, \"numRetries\": 1, " +
        "\"numNoDelayRetries\": 0, \"numMinDelayRetries\": 0, \"numMaxDelayRetries\": 0, \"backoffFunction\": \"linear\"}}}";

    private static async Task<string> MaxDelay(FidelityContext ctx, string arn, string attribute) =>
        ReprJson(await HttpPolicyMember(ctx, arn, attribute, "defaultHealthyRetryPolicy", "maxDelayTarget"));

    /// <summary>Read <paramref name="attribute"/> until its maxDelayTarget is <paramref name="want"/>; fail if it never gets there.</summary>
    private static Task AwaitMaxDelay(FidelityContext ctx, string arn, string attribute, int want) =>
        AwaitHttpPolicyMember(ctx, arn, attribute, "defaultHealthyRetryPolicy", "maxDelayTarget", want,
            seen => $"{attribute} maxDelayTarget stayed {seen}, expected {want}");
}
