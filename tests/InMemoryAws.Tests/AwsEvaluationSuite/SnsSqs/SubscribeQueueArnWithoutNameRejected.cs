// Translated from behavioral/sns__sqs/check_subscribe_queue_arn_without_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.subscribe-queue-arn-without-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscribeQueueArnWithoutNameRejected
{
    private const string Check = "subscribe-queue-arn-without-name-rejected";

    /// <summary>
    /// An sqs subscription whose endpoint is a queue ARN with its queue name cut off is refused
    /// and leaves no subscription, while the full ARN of the same queue subscribes.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.subscribe-queue-arn-without-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-arncut-t-", Check);
        var (_, queueArn) = await CreateQueue(ctx, "sim2real-xsvc-arncut-q-", Check, topicArn);

        await Subscribe(ctx, topicArn, queueArn);

        var truncated = queueArn[..queueArn.LastIndexOf(':')];
        var (bad, error) = await FidelityContext.Capture(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = truncated, ReturnSubscriptionArn = true,
        }));
        if (error is null)
        {
            ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = bad!.SubscriptionArn }), "NotFound"));
            throw Fail("a queue ARN without its queue name was accepted as an sqs endpoint");
        }

        var got = (error.Code, error.Message ?? "");
        Ensure(got == ("InvalidParameter", "Invalid parameter: SQS endpoint ARN"), $"subscribing a queue ARN without its name gave {Py.Repr(got)}");

        var endpoints = (await ByTopic(ctx, topicArn)).Select(s => s.Endpoint).ToList();
        Ensure(endpoints.SequenceEqual([queueArn]), $"the topic lists {endpoints.Count} subscription(s); expected only the full queue ARN");
    }
}
