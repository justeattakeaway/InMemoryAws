// Translated from behavioral/sns__sqs/check_fifo_queue_subscription_to_a_standard_topic_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-queue-subscription-to-a-standard-topic-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoQueueSubscriptionToAStandardTopicRejected
{
    /// <summary>
    /// A FIFO queue cannot subscribe to a standard topic: the refusal is an exact error and moves
    /// none of the topic's subscriber list or SubscriptionsConfirmed/Pending/Deleted counters, which
    /// stay isolated per topic. The positive control subscribes the identical queue to a FIFO topic.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-queue-subscription-to-a-standard-topic-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var std = await MakeTopic(ctx);
        var fifoTopic = await MakeTopic(ctx, fifo: true);
        var fq = await MakeQueue(ctx, fifo: true);
        var sns = ctx.Sns;

        var before = await Counters(ctx, std);
        Ensure(Py.Equal(before, Zero()), $"a freshly created topic must report all three counters at 0, got {Py.Repr(before)}");

        var (code, message) = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest { TopicArn = std, Protocol = "sqs", Endpoint = fq.Arn }));
        Ensure(code == "InvalidParameter", $"a FIFO queue subscribing to a standard topic raised {Py.Repr(code)}");
        Ensure(message == "Invalid parameter: Invalid parameter: Endpoint Reason: FIFO SQS Queues can not be " +
                          "subscribed to standard SNS topics", $"unexpected refusal message {Py.Repr(message)}");

        var leftOn = await ByTopic(ctx, std);
        Ensure(leftOn.Count == 0, $"the rejected call left {Py.Repr(leftOn.Select(Row).ToList())} on the topic");
        var after = await Counters(ctx, std);
        Ensure(Py.Equal(after, before),
            "the rejected Subscribe must not move SubscriptionsConfirmed/Pending/Deleted, got " +
            $"{Py.Repr(after)}, expected {Py.Repr(before)}");

        var ok = await MakeSubscription(ctx, fifoTopic, "sqs", fq.Arn);
        var listed = await Poll(() => SubscriptionsOf(ctx, [std, fifoTopic]), s => s.Count >= 1,
            description: "the control subscription is listed", repr: s => Py.Repr(s.Select(Row).ToList()));
        var pairs = listed.Select(s => (s.TopicArn, s.SubscriptionArn)).ToList();
        Ensure(pairs.SequenceEqual([(fifoTopic, ok)]), $"ListSubscriptions shows {Py.Repr(pairs)}");
        var fifoAfter = await Poll(() => Counters(ctx, fifoTopic), c => c["confirmed"] == 1,
            description: "the FIFO topic's SubscriptionsConfirmed reaches 1", timeoutS: 120.0);
        Ensure(Py.Equal(fifoAfter, new Dictionary<string, int> { ["confirmed"] = 1, ["pending"] = 0, ["deleted"] = 0 }),
            $"the FIFO topic's counters after the control subscribe are {Py.Repr(fifoAfter)}, expected " +
            "confirmed=1, pending=0, deleted=0");
        var stdNow = await Counters(ctx, std);
        Ensure(Py.Equal(stdNow, before),
            "a subscription made on a different topic must not move the standard topic's counters, " +
            $"got {Py.Repr(stdNow)}, expected {Py.Repr(before)}");
    }

    private static Dictionary<string, int> Zero() => new() { ["confirmed"] = 0, ["pending"] = 0, ["deleted"] = 0 };
}
