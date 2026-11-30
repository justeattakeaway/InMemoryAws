// Translated from behavioral/sns__sqs/check_unsubscribe_removes_exactly_one_subscriber_and_a_repeat_is_a_no_op.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.unsubscribe-removes-exactly-one-subscriber-and-a-repeat-is-a-no-op</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnsubscribeRemovesExactlyOneSubscriberAndARepeatIsANoOp
{
    private const string Tag = "sns-sqs-unsubscribe";

    /// <summary>
    /// Unsubscribing one of two SQS subscribers drops the topic's listing to the other ARN and the
    /// account-wide SQS count to one; GetSubscriptionAttributes on the removed ARN then raises NotFound
    /// with its exact message, and a second Unsubscribe on it changes nothing further.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.unsubscribe-removes-exactly-one-subscriber-and-a-repeat-is-a-no-op")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Tag);
        var a = await MakeSubscription(ctx, topic, "sqs", (await MakeQueue(ctx, tag: Tag)).Arn);
        var b = await MakeSubscription(ctx, topic, "sqs", (await MakeQueue(ctx, tag: Tag)).Arn);
        await Poll(() => ByTopic(ctx, topic), s => s.Count == 2,
            description: "the topic lists its 2 subscriptions", repr: s => Py.Repr(s.Select(Row).ToList()));
        var sns = ctx.Sns;
        await sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = a });
        var left = await Poll(() => ByTopic(ctx, topic), s => s.Count < 2,
            description: "the topic lists fewer than 2 subscriptions", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(left.Select(s => s.SubscriptionArn).SequenceEqual([b]),
            $"after unsubscribing {Py.Repr(a)}, the topic lists {Py.Repr(left.Select(s => s.SubscriptionArn).ToList())}, expected only {Py.Repr(b)}");
        var count = SqsCount(await SubscriptionsOf(ctx, [topic]));
        Ensure(count == 1, $"the account-wide SQS count is {count}, expected 1");
        var got = await Refusal(() => sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = a }));
        Ensure(got == ("NotFound", "Subscription does not exist"),
            $"GetSubscriptionAttributes on the removed subscription raised {Py.Repr(got)}");
        var resp = await sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = a });
        Ensure(resp.HttpStatusCode == HttpStatusCode.OK,
            $"a repeat Unsubscribe should succeed idempotently, got {(int)resp.HttpStatusCode}");
        var afterRepeat = await ByTopic(ctx, topic);
        Ensure(afterRepeat.Select(s => s.SubscriptionArn).SequenceEqual([b]),
            "a repeat Unsubscribe should change nothing, but the topic now lists " +
            $"{Py.Repr(afterRepeat.Select(s => s.SubscriptionArn).ToList())}, expected only {Py.Repr(b)}");
    }
}
