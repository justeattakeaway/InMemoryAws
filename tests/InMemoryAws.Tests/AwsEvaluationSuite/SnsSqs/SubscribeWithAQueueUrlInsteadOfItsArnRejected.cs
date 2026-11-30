// Translated from behavioral/sns__sqs/check_subscribe_with_a_queue_url_instead_of_its_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.subscribe-with-a-queue-url-instead-of-its-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscribeWithAQueueUrlInsteadOfItsArnRejected
{
    private const string Check = "subscribe-with-a-queue-url-instead-of-its-arn-rejected";

    /// <summary>
    /// Subscribe with Protocol=sqs and the queue's URL (not its ARN) is rejected and leaves no
    /// subscriber behind. The URL is what CreateQueue hands back, so this is the mistake a caller
    /// actually makes; the same queue then subscribes by its ARN and counts as one.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.subscribe-with-a-queue-url-instead-of-its-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var q = await MakeQueue(ctx, tag: Check);
        var sns = ctx.Sns;
        var (code, message) = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest { TopicArn = topic, Protocol = "sqs", Endpoint = q.Url }));
        Ensure((code, message) == ("InvalidParameter", "Invalid parameter: SQS endpoint ARN"),
            $"Subscribe with a queue URL as the sqs Endpoint raised ({Py.Repr(code)}, {Py.Repr(message)})");
        var left = await ByTopic(ctx, topic);
        Ensure(left.Count == 0, $"the rejected Subscribe left subscriptions behind: {Py.Repr(left.Select(Row).ToList())}");
        var ok = await MakeSubscription(ctx, topic, "sqs", q.Arn); // positive control: the ARN form works
        var listed = await Poll(() => SubscriptionsOf(ctx, [topic]), s => s.Count >= 1,
            description: "the control subscription is listed", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(listed.Select(s => (s.SubscriptionArn, s.Endpoint)).SequenceEqual([(ok, q.Arn)]),
            $"after the control, ListSubscriptions shows {Py.Repr(listed.Select(Row).ToList())}");
    }
}
