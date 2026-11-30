// Translated from behavioral/sns__sqs/check_subscribe_to_a_nonexistent_topic_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.subscribe-to-a-nonexistent-topic-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscribeToANonexistentTopicRejected
{
    private const string Check = "subscribe-to-a-nonexistent-topic-rejected";

    /// <summary>
    /// Subscribe naming a topic that does not exist raises NotFound and creates no subscription
    /// anywhere: the account-wide listing holds none for the missing topic, while the same queue's
    /// subscription to a real topic (the positive control) is counted.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.subscribe-to-a-nonexistent-topic-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var real = await MakeTopic(ctx, tag: Check);
        var q = await MakeQueue(ctx, tag: Check);
        var missing = $"{real}-missing";
        var sns = ctx.Sns;
        var (code, message) = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest { TopicArn = missing, Protocol = "sqs", Endpoint = q.Arn }));
        Ensure(code == "NotFound", $"Subscribe to a nonexistent topic raised {Py.Repr(code)}");
        Ensure(message == "Topic does not exist", $"unexpected NotFound message for Subscribe: {Py.Repr(message)}");
        var ok = await MakeSubscription(ctx, real, "sqs", q.Arn);
        var listed = await Poll(() => SubscriptionsOf(ctx, [real, missing]), s => s.Count >= 1,
            description: "the control subscription is listed", repr: s => Py.Repr(s.Select(Row).ToList()));
        var pairs = listed.Select(s => (s.TopicArn, s.SubscriptionArn)).ToList();
        Ensure(pairs.SequenceEqual([(real, ok)]), $"ListSubscriptions shows {Py.Repr(pairs)}, expected only the control on the real topic");
    }
}
