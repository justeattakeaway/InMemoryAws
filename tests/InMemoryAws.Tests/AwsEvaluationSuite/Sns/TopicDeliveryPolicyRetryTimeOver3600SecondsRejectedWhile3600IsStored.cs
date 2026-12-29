// Translated from behavioral/sns/check_topic_delivery_policy_retry_time_over_3600_seconds_rejected_while_3600_is_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsTopicDeliveryPolicyReads;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-delivery-policy-retry-time-over-3600-seconds-rejected-while-3600-is-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicDeliveryPolicyRetryTimeOver3600SecondsRejectedWhile3600IsStored
{
    private const string Check = "topic-delivery-policy-retry-time-over-3600-seconds-rejected-while-3600-is-stored";

    private const string Prefix = "Invalid parameter: DeliveryPolicy: http.defaultHealthyRetryPolicy";

    private const string AtLimit = """{"minDelayTarget": 100, "maxDelayTarget": 100, "numRetries": 36, "numMinDelayRetries": 36}""";

    private const string Over = """{"minDelayTarget": 100, "maxDelayTarget": 100, "numRetries": 37, "numMinDelayRetries": 37}""";

    /// <summary>
    /// A topic HTTP retry policy whose retries add up to 3600 s is stored, and one 100 s retry more
    /// is refused for its total retry time while the stored policy stays as it was.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
    /// </summary>
    [Test]
    [DisplayName("sns.topic-delivery-policy-retry-time-over-3600-seconds-rejected-while-3600-is-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await NewTopic(ctx);
        await SetDeliveryPolicy(ctx, topic, RetryPolicy(AtLimit));
        var stored = await StoredRetryPolicy(ctx, topic);
        Ensure(JsonNode.DeepEquals(stored, JsonNode.Parse(AtLimit)), $"36 retries of 100 s were stored as {ReprJson(stored)}");

        var got = await RefusedOr("expected a refusal, but the call succeeded", () => SetDeliveryPolicy(ctx, topic, RetryPolicy(Over)));
        Ensure(got == ("InvalidParameter", $"{Prefix}: Total policy retry time cannot be greater than 3600 seconds"),
            $"37 retries of 100 s were refused with {Py.Repr(got)}");
        stored = await StoredRetryPolicy(ctx, topic);
        Ensure(JsonNode.DeepEquals(stored, JsonNode.Parse(AtLimit)), $"after the refused update the topic holds {ReprJson(stored)}");
    }

    /// <summary>The healthy retry policy the topic's stored DeliveryPolicy holds.</summary>
    private static Task<JsonObject> StoredRetryPolicy(FidelityContext ctx, string topicArn) =>
        HealthyRetryPolicy(ctx, topicArn, "DeliveryPolicy", raw => $"the topic reports no DeliveryPolicy: {raw}");

    private static string RetryPolicy(string fields) => $"{{\"http\": {{\"defaultHealthyRetryPolicy\": {fields}}}}}";

    private static async Task<string> NewTopic(FidelityContext ctx)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-sns-retrytime-");
        var arn = await TopicNamed(ctx, name, Check);
        EnsureFullMatch(ArnPattern(ctx, "sns", name), arn, $"CreateTopic returned {Py.Repr(arn)}, not an ARN for topic {Py.Repr(name)}");
        return arn;
    }
}
