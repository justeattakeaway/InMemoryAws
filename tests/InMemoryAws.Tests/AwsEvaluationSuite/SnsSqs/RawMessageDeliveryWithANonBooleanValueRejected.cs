// Translated from behavioral/sns__sqs/check_raw_message_delivery_with_a_non_boolean_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.raw-message-delivery-with-a-non-boolean-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RawMessageDeliveryWithANonBooleanValueRejected
{
    private const string Check = "raw-message-delivery-with-a-non-boolean-value-rejected";

    /// <summary>
    /// Subscribe with RawMessageDelivery="yes" is rejected before any subscription is created, so
    /// the topic's subscriber count stays zero; "true" is accepted and recorded.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.raw-message-delivery-with-a-non-boolean-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var q = await MakeQueue(ctx, tag: Check);
        var sns = ctx.Sns;
        var (code, msg) = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topic, Protocol = "sqs", Endpoint = q.Arn, Attributes = new() { ["RawMessageDelivery"] = "yes" },
        }));
        Ensure(code == "InvalidParameter", $"RawMessageDelivery='yes' raised {Py.Repr(code)}: {Py.Repr(msg)}");
        Ensure(msg == "Invalid parameter: Attributes Reason: RawMessageDelivery: Invalid value [yes]. Must be true or false.",
            $"the refusal's message was {Py.Repr(msg)}");
        var left = await SubscriptionsOf(ctx, [topic]);
        Ensure(left.Count == 0, $"the rejected call left {Py.Repr(left.Select(Row).ToList())} in ListSubscriptions");
        var ok = await MakeSubscription(ctx, topic, "sqs", q.Arn, attributes: new() { ["RawMessageDelivery"] = "true" });
        var raw = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = ok })).Attributes["RawMessageDelivery"];
        Ensure(raw == "true", $"the control subscription reads RawMessageDelivery={Py.Repr(raw)}");
    }
}
