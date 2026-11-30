// Translated from behavioral/sns__sqs/check_list_subscriptions_by_topic_on_a_nonexistent_topic_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.list-subscriptions-by-topic-on-a-nonexistent-topic-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListSubscriptionsByTopicOnANonexistentTopicRejected
{
    private const string Check = "list-subscriptions-by-topic-on-a-nonexistent-topic-rejected";

    /// <summary>
    /// ListSubscriptionsByTopic on a topic that never existed raises NotFound rather than returning
    /// an empty list. The positive control is a real topic, same call, listing its one subscriber.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.list-subscriptions-by-topic-on-a-nonexistent-topic-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var real = await MakeTopic(ctx, tag: Check);
        var sub = await MakeSubscription(ctx, real, "sqs", (await MakeQueue(ctx, tag: Check)).Arn);
        var sns = ctx.Sns;
        var missing = $"{real}-missing";
        var (code, message) = await Refusal(() => sns.ListSubscriptionsByTopicAsync(new ListSubscriptionsByTopicRequest { TopicArn = missing }));
        Ensure((code, message) == ("NotFound", "Topic does not exist"),
            $"ListSubscriptionsByTopic on a missing topic raised ({Py.Repr(code)}, {Py.Repr(message)}), " +
            "expected ('NotFound', 'Topic does not exist')");
        var listed = await Poll(() => ByTopic(ctx, real), s => s.Count >= 1,
            description: "the real topic lists its subscriber", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(listed.Select(s => s.SubscriptionArn).SequenceEqual([sub]), $"the real topic lists {Py.Repr(listed.Select(Row).ToList())}");
    }
}
