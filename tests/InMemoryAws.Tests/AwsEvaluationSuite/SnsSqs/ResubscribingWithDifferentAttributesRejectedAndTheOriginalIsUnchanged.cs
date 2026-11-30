// Translated from behavioral/sns__sqs/check_resubscribing_with_different_attributes_rejected_and_the_original_is_unchanged.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.resubscribing-with-different-attributes-rejected-and-the-original-is-unchanged</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResubscribingWithDifferentAttributesRejectedAndTheOriginalIsUnchanged
{
    private const string Check = "resubscribing-with-different-attributes-rejected-and-the-original-is-unchanged";

    /// <summary>
    /// A conflicting re-subscribe is refused with the exact InvalidParameter message, and changes
    /// nothing: not the original subscription's attribute, not the format it is already delivering
    /// in, and not the subscriber count.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.resubscribing-with-different-attributes-rejected-and-the-original-is-unchanged")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var q = await MakeQueue(ctx, allowTopic: topic, tag: Check);
        var orig = await MakeSubscription(ctx, topic, "sqs", q.Arn, attributes: new() { ["RawMessageDelivery"] = "true" });
        var sns = ctx.Sns;
        var (code, message) = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topic, Protocol = "sqs", Endpoint = q.Arn, Attributes = new() { ["RawMessageDelivery"] = "false" },
        }));
        Ensure(code == "InvalidParameter", $"a conflicting re-subscribe raised {Py.Repr(code)}");
        Ensure(message == "Invalid parameter: Attributes Reason: Subscription already exists with different attributes",
            $"the refusal must name the attribute conflict as the cause, got {Py.Repr(message)}");
        var raw = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = orig })).Attributes["RawMessageDelivery"];
        Ensure(raw == "true", $"the rejected call changed RawMessageDelivery to {Py.Repr(raw)}");

        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = "still-raw-after-the-rejected-call" });
        var delivered = await Drain(ctx, q.Url, want: 1);
        Ensure(delivered.Count == 1, $"expected the one probe message, got {Py.Repr(delivered.Select(m => m.Body).ToList())}");
        Ensure(delivered[0].Body == "still-raw-after-the-rejected-call",
            "RawMessageDelivery must still be driving raw delivery after the rejected flip to " +
            $"'false'; the queue got {Py.Repr(delivered[0].Body)} instead of the bare message body");

        var same = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topic, Protocol = "sqs", Endpoint = q.Arn, Attributes = new() { ["RawMessageDelivery"] = "true" },
        })).SubscriptionArn;
        Ensure(same == orig, $"an identical re-subscribe returned {Py.Repr(same)}, expected {Py.Repr(orig)}");
        var count = SqsCount(await SubscriptionsOf(ctx, [topic]));
        Ensure(count == 1, $"the SQS count is {count}, expected the one original subscriber");
    }
}
