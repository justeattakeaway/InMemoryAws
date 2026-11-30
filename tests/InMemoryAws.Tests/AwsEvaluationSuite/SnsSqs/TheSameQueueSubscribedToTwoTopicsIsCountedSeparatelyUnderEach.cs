// Translated from behavioral/sns__sqs/check_the_same_queue_subscribed_to_two_topics_is_counted_separately_under_each.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.the-same-queue-subscribed-to-two-topics-is-counted-separately-under-each</summary>
[Category("AwsEvaluationSuite")]
public sealed class TheSameQueueSubscribedToTwoTopicsIsCountedSeparatelyUnderEach
{
    private const string Check = "the-same-queue-subscribed-to-two-topics-is-counted-separately-under-each";

    /// <summary>
    /// The same SQS queue subscribed to two different topics is two independent, separately
    /// counted subscriptions; unsubscribing one leaves the other's count and listing untouched.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.the-same-queue-subscribed-to-two-topics-is-counted-separately-under-each")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicA = await MakeTopic(ctx, tag: Check);
        var topicB = await MakeTopic(ctx, tag: Check);
        var queue = await MakeQueue(ctx, tag: Check);
        var subA = await MakeSubscription(ctx, topicA, "sqs", queue.Arn);
        var subB = await MakeSubscription(ctx, topicB, "sqs", queue.Arn);
        Ensure(subA != subB,
            "subscribing the same queue to two different topics should mint two distinct " +
            $"SubscriptionArns, got the same one {Py.Repr(subA)} for both");
        Ensure(subA.StartsWith($"{topicA}:", StringComparison.Ordinal) && subB.StartsWith($"{topicB}:", StringComparison.Ordinal),
            $"each SubscriptionArn should extend its own topic's ARN, got {Py.Repr(subA)} under {Py.Repr(topicA)} " +
            $"and {Py.Repr(subB)} under {Py.Repr(topicB)}");

        var byA = await Poll(() => ByTopic(ctx, topicA), s => s.Count == 1,
            description: "topic A lists its 1 subscription", repr: s => Py.Repr(s.Select(Row).ToList()));
        var byB = await Poll(() => ByTopic(ctx, topicB), s => s.Count == 1,
            description: "topic B lists its 1 subscription", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(byA.Select(s => s.SubscriptionArn).SequenceEqual([subA]),
            $"topic A lists {Py.Repr(byA.Select(s => s.SubscriptionArn).ToList())}, expected only {Py.Repr(subA)}");
        Ensure(byB.Select(s => s.SubscriptionArn).SequenceEqual([subB]),
            $"topic B lists {Py.Repr(byB.Select(s => s.SubscriptionArn).ToList())}, expected only {Py.Repr(subB)}");
        var countA = SqsCount(await SubscriptionsOf(ctx, [topicA]));
        var countB = SqsCount(await SubscriptionsOf(ctx, [topicB]));
        Ensure((countA, countB) == (1, 1),
            $"per-topic SQS counts are ({countA}, {countB}), expected (1, 1): the same queue " +
            "endpoint must not be deduplicated across different topics");

        var sns = ctx.Sns;
        await sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subA });
        var leftA = await Poll(() => ByTopic(ctx, topicA), s => s.Count == 0,
            description: "topic A lists no subscriptions", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(leftA.Count == 0, $"after unsubscribing {Py.Repr(subA)}, topic A still lists {Py.Repr(leftA.Select(Row).ToList())}");
        var stillB = await ByTopic(ctx, topicB);
        Ensure(stillB.Select(s => s.SubscriptionArn).SequenceEqual([subB]),
            "unsubscribing topic A's subscription should not affect topic B, which lists " +
            $"{Py.Repr(stillB.Select(s => s.SubscriptionArn).ToList())}, expected {Py.Repr(new List<string> { subB })}");
        var bCount = SqsCount(await SubscriptionsOf(ctx, [topicB]));
        Ensure(bCount == 1,
            $"topic B's SQS count after unsubscribing topic A's subscription is {bCount}, expected 1 (unchanged)");
    }
}
