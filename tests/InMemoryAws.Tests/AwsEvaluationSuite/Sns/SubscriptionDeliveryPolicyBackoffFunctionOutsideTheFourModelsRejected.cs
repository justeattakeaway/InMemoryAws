// Translated from behavioral/sns/check_subscription_delivery_policy_backoff_function_outside_the_four_models_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.subscription-delivery-policy-backoff-function-outside-the-four-models-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscriptionDeliveryPolicyBackoffFunctionOutsideTheFourModelsRejected
{
    private static readonly string[] Models = ["arithmetic", "exponential", "geometric", "linear"];

    private static string RefusalMessage(string backoff) =>
        "Invalid parameter: DeliveryPolicy: Invalid JSON member value " +
        $"[healthyRetryPolicy.backoffFunction]: the value [{backoff}] is not a valid backoff function";

    /// <summary>
    /// A subscription DeliveryPolicy takes each of the four backoff models (a capitalised name
    /// reads back in lower case); any other backoffFunction is refused InvalidParameter and
    /// stores nothing.
    /// </summary>
    [Test]
    [DisplayName("sns.subscription-delivery-policy-backoff-function-outside-the-four-models-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicName = FidelityContext.UniqueName("sim2real-backoff-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = topicName, Tags = [new() { Key = "sim2real", Value = topicName }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        // An sqs endpoint is confirmed at once; nothing is published, so no delivery is attempted.
        var queueArn = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{FidelityContext.UniqueName("sim2real-backoff-q-")}";
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));

        // Each documented model is accepted and is what a later read returns.
        foreach (var model in Models)
        {
            await Set(sns, subArn, model);
            var stored = await StoredBackoff(sns, subArn);
            Ensure(stored == model, $"after setting backoffFunction {Py.Repr(model)} the read returned {Py.Repr(stored)}");
        }

        // An undocumented model is refused and the last accepted one stays.
        var got = await Refusal(() => Set(sns, subArn, "quadratic"));
        Ensure(got == ("InvalidParameter", RefusalMessage("quadratic")), $"backoffFunction 'quadratic' answered {Py.Repr(got)}");
        var kept = await StoredBackoff(sns, subArn);
        Ensure(kept == "linear", $"the refused policy replaced the stored model with {Py.Repr(kept)}");

        // A documented name in another letter case names its model and is stored in lower case.
        await Set(sns, subArn, "Exponential");
        kept = await StoredBackoff(sns, subArn);
        Ensure(kept == "exponential", $"after setting 'Exponential' the read returned {Py.Repr(kept)}");

        // A near miss of a documented name is refused and leaves the stored model in place.
        got = await Refusal(() => Set(sns, subArn, "linears"));
        Ensure(got == ("InvalidParameter", RefusalMessage("linears")), $"backoffFunction 'linears' answered {Py.Repr(got)}");
        kept = await StoredBackoff(sns, subArn);
        Ensure(kept == "exponential", $"the refused policy replaced the stored model with {Py.Repr(kept)}");
    }

    /// <summary><c>json.dumps</c> of a healthy retry policy using <paramref name="backoff"/>.</summary>
    private static string Policy(string backoff) =>
        "{\"healthyRetryPolicy\": {\"minDelayTarget\": 5, \"maxDelayTarget\": 40, \"numRetries\": 6, \"numNoDelayRetries\": 1, " +
        $"\"numMinDelayRetries\": 1, \"numMaxDelayRetries\": 1, \"backoffFunction\": \"{backoff}\"}}}}";

    private static Task<SetSubscriptionAttributesResponse> Set(AmazonSimpleNotificationServiceClient sns, string subArn, string backoff) =>
        sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = subArn, AttributeName = "DeliveryPolicy", AttributeValue = Policy(backoff),
        });

    private static async Task<string?> StoredBackoff(AmazonSimpleNotificationServiceClient sns, string subArn)
    {
        var raw = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn }))
            .Attributes?.GetValueOrDefault("DeliveryPolicy");
        Ensure(!string.IsNullOrEmpty(raw), $"the subscription carries no DeliveryPolicy: {Py.Repr(raw)}");
        return (string?)JsonNode.Parse(raw)!["healthyRetryPolicy"]!["backoffFunction"];
    }
}
