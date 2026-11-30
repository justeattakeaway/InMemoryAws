// Translated from behavioral/sns__sqs/check_sqs_subscriber_without_a_queue_policy_is_counted_but_delivery_blocked.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.sqs-subscriber-without-a-queue-policy-is-counted-but-delivery-blocked</summary>
[Category("AwsEvaluationSuite")]
public sealed class SqsSubscriberWithoutAQueuePolicyIsCountedButDeliveryBlocked
{
    private const string Check = "sqs-subscriber-without-a-queue-policy-is-counted-but-delivery-blocked";
    private const int DeliveryDeadlineS = 120;

    /// <summary>
    /// A subscriber whose queue grants SNS nothing is counted like any other, but receives nothing until the grant is added.
    /// SNS confirms an SQS subscription without consulting the queue's policy, so a subscriber count can include one SNS is not authorised to deliver to.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.sqs-subscriber-without-a-queue-policy-is-counted-but-delivery-blocked")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.SnsUngrantedQueues, "Kept deliberately: a queue with no policy still receives SNS deliveries, so the policy-less subscriber is not blocked")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var control = await MakeQueue(ctx, allowTopic: topic, tag: Check);
        var broken = await MakeQueue(ctx, tag: Check); // no policy: SNS may not SendMessage to it
        await MakeSubscription(ctx, topic, "sqs", control.Arn);
        await MakeSubscription(ctx, topic, "sqs", broken.Arn);
        var count = SqsCount(await Poll(() => SubscriptionsOf(ctx, [topic]), s => s.Count == 2,
            description: "both subscriptions listed", repr: s => Py.Repr(s.Select(Row).ToList())));
        Ensure(count == 2, $"both subscribers must be counted regardless of policy, got {count}");
        var sns = ctx.Sns;

        // Barrier: publish until the CONTROL receives, then require 3 further control deliveries.
        var first = await PublishUntil(ctx, sns, topic, control.Url, "pre");
        Ensure(first is not null, $"the control queue never received within {DeliveryDeadlineS}s");
        var barrier = new HashSet<string>();
        for (var i = 0; i < 3; i++)
        {
            barrier.Add((await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"pre-{FidelityContext.UniqueName("")}" })).MessageId);
        }

        var arrived = new HashSet<string>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(DeliveryDeadlineS) && !barrier.IsSubsetOf(arrived))
        {
            arrived.UnionWith((await Drain(ctx, control.Url, want: 1, timeoutS: 10.0)).Select(m => (string)JsonNode.Parse(m.Body)!["MessageId"]!));
        }

        Ensure(barrier.IsSubsetOf(arrived),
            $"the control received {Py.Repr(SortedSet(arrived))}, expected the 3 barrier messages {Py.Repr(SortedSet(barrier))}");
        var leaked = await Drain(ctx, broken.Url, want: 1, timeoutS: 10.0);
        Ensure(leaked.Count == 0,
            $"the policy-less queue received {leaked.Count} message(s) while the control received " +
            $"{barrier.Count + 1}: {Py.Repr(leaked.Select(m => m.Body[..Math.Min(120, m.Body.Length)]).ToList())}");

        // Repair the ONE broken thing and require the same queue to receive.
        await AllowTopic(ctx, broken.Url, broken.Arn, topic);
        var repaired = await PublishUntil(ctx, sns, topic, broken.Url, "post");
        Ensure(repaired is not null,
            "after granting the topic SendMessage, the queue still received nothing within " +
            $"{DeliveryDeadlineS}s -- the barrier above proves nothing if it cannot receive at all");
    }

    /// <summary>Publish a NEW message per round until one arrives at <paramref name="url"/>; return its MessageId or null.</summary>
    private static async Task<string?> PublishUntil(FidelityContext ctx, AmazonSimpleNotificationServiceClient sns, string topic, string url, string label)
    {
        var sent = new HashSet<string>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(DeliveryDeadlineS))
        {
            sent.Add((await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"{label}-{FidelityContext.UniqueName("")}" })).MessageId);
            foreach (var m in await Drain(ctx, url, want: 1, timeoutS: 10.0))
            {
                if (JsonNode.Parse(m.Body)!["MessageId"] is JsonValue v && sent.Contains(v.GetValue<string>()))
                {
                    return v.GetValue<string>();
                }
            }
        }

        return null;
    }
}
