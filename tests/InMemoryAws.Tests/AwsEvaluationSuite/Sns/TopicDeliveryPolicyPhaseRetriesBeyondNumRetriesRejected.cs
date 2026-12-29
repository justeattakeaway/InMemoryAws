// Translated from behavioral/sns/check_topic_delivery_policy_phase_retries_beyond_num_retries_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsTopicDeliveryPolicyReads;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-delivery-policy-phase-retries-beyond-num-retries-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicDeliveryPolicyPhaseRetriesBeyondNumRetriesRejected
{
    private const string Check = "topic-delivery-policy-phase-retries-beyond-num-retries-rejected";

    private const string Prefix = "Invalid parameter: DeliveryPolicy: http.defaultHealthyRetryPolicy";

    private const string Exact =
        """{"minDelayTarget": 2, "maxDelayTarget": 8, "numRetries": 6, "numNoDelayRetries": 1, "numMinDelayRetries": 2, "numMaxDelayRetries": 3}""";

    private const string Beyond =
        """{"minDelayTarget": 2, "maxDelayTarget": 8, "numRetries": 6, "numNoDelayRetries": 1, "numMinDelayRetries": 2, "numMaxDelayRetries": 4}""";

    /// <summary>
    /// A topic HTTP retry policy whose no-delay, minimum-delay and maximum-delay retries add up to
    /// more than numRetries is refused, while phases adding up to exactly numRetries are stored.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
    /// </summary>
    [Test]
    [DisplayName("sns.topic-delivery-policy-phase-retries-beyond-num-retries-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await NewTopic(ctx);
        await SetDeliveryPolicy(ctx, topic, RetryPolicy(Exact));
        var stored = await StoredRetryPolicy(ctx, topic);
        Ensure(JsonNode.DeepEquals(stored, JsonNode.Parse(Exact)), $"phases adding up to numRetries were stored as {ReprJson(stored)}");

        var got = await RefusedOr("expected a refusal, but the call succeeded", () => SetDeliveryPolicy(ctx, topic, RetryPolicy(Beyond)));
        Ensure(got == ("InvalidParameter",
            $"{Prefix}.numRetries must be greater than or equal to total of " +
            "numMinDelayRetries, numNoDelayRetries and numMaxDelayRetries"),
            $"phases adding up to one more than numRetries were refused with {Py.Repr(got)}");
        stored = await StoredRetryPolicy(ctx, topic);
        Ensure(JsonNode.DeepEquals(stored, JsonNode.Parse(Exact)), $"after the refused update the topic holds {ReprJson(stored)}");
    }

    /// <summary>The healthy retry policy the topic's stored DeliveryPolicy holds.</summary>
    private static Task<JsonObject> StoredRetryPolicy(FidelityContext ctx, string topicArn) =>
        HealthyRetryPolicy(ctx, topicArn, "DeliveryPolicy", raw => $"the topic reports no DeliveryPolicy: {raw}");

    private static string RetryPolicy(string fields) => $"{{\"http\": {{\"defaultHealthyRetryPolicy\": {fields}}}}}";

    private static async Task<string> NewTopic(FidelityContext ctx)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-sns-phasecount-");
        var arn = await TopicNamed(ctx, name, Check);
        EnsureFullMatch(ArnPattern(ctx, "sns", name), arn, $"CreateTopic returned {Py.Repr(arn)}, not an ARN for topic {Py.Repr(name)}");
        return arn;
    }
}
