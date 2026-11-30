// Translated from behavioral/sns__sqs/check_delivery_policy_on_an_sqs_subscription_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.delivery-policy-on-an-sqs-subscription-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeliveryPolicyOnAnSqsSubscriptionRejected
{
    private const string Check = "delivery-policy-on-an-sqs-subscription-rejected";

    private static JsonObject Valid() => new()
    {
        ["healthyRetryPolicy"] = new JsonObject
        {
            ["minDelayTarget"] = 20, ["maxDelayTarget"] = 20, ["numRetries"] = 3,
            ["numMaxDelayRetries"] = 0, ["numNoDelayRetries"] = 0,
            ["numMinDelayRetries"] = 0, ["backoffFunction"] = "linear",
        },
    };

    /// <summary>
    /// An SQS subscription's DeliveryPolicy is schema-validated the same way a topic's HTTP one is:
    /// a retry count above the documented maximum of 100 is refused InvalidParameter and stores nothing,
    /// even though SQS delivery never consults retries; a legal value is still accepted afterward.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.delivery-policy-on-an-sqs-subscription-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-scn-subtopic-", Check);
        var (_, queueArn) = await CreateQueue(ctx, "sim2real-scn-subq-", Check);
        var sub = await Subscribe(ctx, topic, queueArn);

        // Positive control: a well-formed retry policy is accepted and stored.
        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "DeliveryPolicy", AttributeValue = Valid().ToJsonString(),
        });
        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(NumRetries(attrs) == 3, $"the control DeliveryPolicy did not round-trip: {Py.Repr(attrs.GetValueOrDefault("DeliveryPolicy"))}");

        // Break exactly one thing: numRetries above the documented maximum of 100.
        var bad = Valid();
        bad["healthyRetryPolicy"]!["numRetries"] = 200;
        var (code, msg) = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "DeliveryPolicy", AttributeValue = bad.ToJsonString(),
        }));
        Ensure(code == "InvalidParameter", $"an out-of-range retry count on an sqs subscription answered {Py.Repr(code)}: {Py.Repr(msg)}");
        Ensure(msg == "Invalid parameter: DeliveryPolicy: healthyRetryPolicy.numRetries must be less than or equal to 100",
            $"the refusal's message was {Py.Repr(msg)}");

        // Effect absent: the rejected write left the control policy exactly as it was.
        attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(NumRetries(attrs) == 3,
            "the refused write must store nothing, the subscription reads DeliveryPolicy=" +
            $"{Py.Repr(attrs.GetValueOrDefault("DeliveryPolicy"))}");

        // A different legal value is still accepted on the same subscription afterward.
        var good = Valid();
        good["healthyRetryPolicy"]!["numRetries"] = 5;
        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "DeliveryPolicy", AttributeValue = good.ToJsonString(),
        });
        attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(NumRetries(attrs) == 5,
            "a legal DeliveryPolicy update after the rejection should still take effect, got " +
            $"{Py.Repr(attrs.GetValueOrDefault("DeliveryPolicy"))}");
    }

    private static int NumRetries(Dictionary<string, string> attrs) =>
        JsonNode.Parse(attrs["DeliveryPolicy"])!["healthyRetryPolicy"]!["numRetries"]!.GetValue<int>();
}
