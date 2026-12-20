// Translated from behavioral/sns__sqs/check_fifo_topic_standard_queue_subscription_accepts_a_standard_dlq.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-standard-queue-subscription-accepts-a-standard-dlq</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicStandardQueueSubscriptionAcceptsAStandardDlq
{
    private const string Check = "fifo-topic-standard-queue-subscription-accepts-a-standard-dlq";

    /// <summary>
    /// A FIFO topic takes a standard SQS subscriber whose RedrivePolicy names a standard DLQ:
    /// the subscription stores that policy, is confirmed at once, and delivers a published message.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-standard-queue-subscription-accepts-a-standard-dlq")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var @base = FidelityContext.UniqueName("sim2real-xsvc-fifo-redrive-");

        var (_, dlqArn) = await NamedQueue(ctx, $"{@base}-dlq", Check);
        var (epUrl, epArn) = await NamedQueue(ctx, $"{@base}-ep", Check);

        var topicName = $"{@base}.fifo";
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = topicName,
            Attributes = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));
        EnsureTopicArn(ctx, topicArn, topicName);

        // The endpoint queue admits only this topic as a sender.
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = epUrl, Attributes = new() { ["Policy"] = TopicOnlyPolicy(epArn, topicArn) },
        });

        var redrive = new JsonObject { ["deadLetterTargetArn"] = dlqArn };
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = epArn,
            Attributes = new() { ["RedrivePolicy"] = redrive.ToJsonString() },
            ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));
        EnsureSubscriptionArn(topicArn, subArn);

        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(attrs["RedrivePolicy"]), redrive),
            $"stored RedrivePolicy {Py.Repr(attrs.GetValueOrDefault("RedrivePolicy"))}, expected {ReprJson(redrive)}");
        Ensure(attrs["PendingConfirmation"] == "false",
            $"PendingConfirmation was {Py.Repr(attrs.GetValueOrDefault("PendingConfirmation"))} " +
            "for a same-account sqs subscriber");
        var read = (attrs["Protocol"], attrs["Endpoint"], attrs["TopicArn"]);
        Ensure(read == ("sqs", epArn, topicArn),
            $"subscription reads back as {Py.Repr(attrs.GetValueOrDefault("Protocol"))} to a different endpoint or topic");

        var body = $"order-{@base[^8..]}";
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body, MessageGroupId = "g1" });
        var got = await ReceiveOne(ctx, epUrl, 120.0);
        var envelope = JsonNode.Parse(got.Body)!.AsObject();
        Ensure(Get(envelope, "Type") == "Notification" && Get(envelope, "Message") == body && Get(envelope, "TopicArn") == topicArn,
            $"the endpoint queue received {ReprJson(envelope)}");
    }

    /// <summary>The first message that reaches <paramref name="url"/> within the budget.</summary>
    private static async Task<Message> ReceiveOne(FidelityContext ctx, string url, double budgetS)
    {
        var budget = Budget(ctx, 20.0, budgetS, 30);
        var started = FidelityTime.StartNew();
        while (started.Elapsed < budget)
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 5 })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }
        }

        throw Fail($"no message reached the endpoint queue within {budgetS.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}s");
    }
}
