// Translated from behavioral/sns/check_topic_delivery_policy_min_delay_above_max_delay_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsTopicDeliveryPolicyReads;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-delivery-policy-min-delay-above-max-delay-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicDeliveryPolicyMinDelayAboveMaxDelayRejected
{
    private const string Check = "topic-delivery-policy-min-delay-above-max-delay-rejected";

    /// <summary>
    /// A topic DeliveryPolicy whose minDelayTarget exceeds its maxDelayTarget is refused with
    /// InvalidParameter and leaves the stored policy as it was; equal delays are accepted.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
    /// </summary>
    [Test]
    [DisplayName("sns.topic-delivery-policy-min-delay-above-max-delay-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var arn = await TopicNamed(ctx, FidelityContext.UniqueName("sim2real-sns-mindelay-"), Check, gone: []);

        // Legal neighbour: the minimum delay may equal the maximum.
        await SetDeliveryPolicy(ctx, arn, Policy(15, 15));
        await UntilDelays(ctx, arn, "DeliveryPolicy", (15, 15));
        await UntilDelays(ctx, arn, "EffectiveDeliveryPolicy", (15, 15));

        var (code, message) = await RefusedOr("the delivery policy was accepted although it should be refused",
            () => SetDeliveryPolicy(ctx, arn, Policy(16, 15)));
        Ensure((code, message) == (
            "InvalidParameter",
            "Invalid parameter: DeliveryPolicy: http.defaultHealthyRetryPolicy.maxDelayTarget must be " +
            "greater than or equal to minDelayTarget"),
            $"minDelayTarget 16 over maxDelayTarget 15 was refused as {Py.Repr(code)}: {Py.Repr(message)}");

        var stored = await RetryPolicy(ctx, arn, "DeliveryPolicy");
        var effective = await RetryPolicy(ctx, arn, "EffectiveDeliveryPolicy");
        Ensure(Delays(stored) == (15, 15), $"the refused policy changed the stored DeliveryPolicy: {ReprJson(stored)}");
        Ensure(Delays(effective) == (15, 15), $"the refused policy changed the EffectiveDeliveryPolicy: {ReprJson(effective)}");

        // The same raise succeeds once the maximum moves with it.
        await SetDeliveryPolicy(ctx, arn, Policy(16, 16));
        var final = await UntilDelays(ctx, arn, "EffectiveDeliveryPolicy", (16, 16));
        Ensure((int?)final["numRetries"] == 4, $"the accepted policy lost its numRetries: {ReprJson(final)}");
    }

    /// <summary>A topic-level HTTP delivery policy whose backoff phase spans the two delays, in seconds.</summary>
    private static string Policy(int minDelay, int maxDelay) =>
        $"{{\"http\": {{\"defaultHealthyRetryPolicy\": {{\"minDelayTarget\": {minDelay}, \"maxDelayTarget\": {maxDelay}, \"numRetries\": 4, " +
        "\"numNoDelayRetries\": 0, \"numMinDelayRetries\": 0, \"numMaxDelayRetries\": 0, \"backoffFunction\": \"linear\"}, " +
        "\"disableSubscriptionOverrides\": false}}";

    private static Task<JsonObject> RetryPolicy(FidelityContext ctx, string arn, string attribute) =>
        HealthyRetryPolicy(ctx, arn, attribute, raw => $"topic attribute {attribute} is missing or empty: {raw}");

    private static (int? Min, int? Max) Delays(JsonObject policy) => ((int?)policy["minDelayTarget"], (int?)policy["maxDelayTarget"]);

    /// <summary>Poll the topic until <paramref name="attribute"/> carries the (min, max) delay pair <paramref name="want"/>.</summary>
    private static async Task<JsonObject> UntilDelays(FidelityContext ctx, string arn, string attribute, (int, int) want)
    {
        var budget = BoundedWait(ctx, floor: 5.0, cap: 60.0, reserve: 30.0);
        var started = FidelityTime.StartNew();
        while (true)
        {
            var got = await RetryPolicy(ctx, arn, attribute);
            if (Delays(got) == want)
            {
                return got;
            }

            if (started.Elapsed.TotalSeconds >= budget)
            {
                throw Fail($"{attribute} never showed delays {Py.Repr(want)}; last read {ReprJson(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
