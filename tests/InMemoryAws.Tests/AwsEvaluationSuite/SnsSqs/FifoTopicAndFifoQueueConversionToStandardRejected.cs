// Translated from behavioral/sns__sqs/check_fifo_topic_and_fifo_queue_conversion_to_standard_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-and-fifo-queue-conversion-to-standard-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicAndFifoQueueConversionToStandardRejected
{
    private const string Check = "fifo-topic-and-fifo-queue-conversion-to-standard-rejected";

    /// <summary>
    /// Neither a FIFO topic nor its FIFO queue subscriber can be turned standard: both attribute
    /// writes are refused while a mutable FIFO attribute updates, and the pair still demands and
    /// delivers a MessageGroupId afterwards.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-and-fifo-queue-conversion-to-standard-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-xsvc-fifoimmut-");

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = $"{name}.fifo",
            Attributes = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "false" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));
        var (url, queueArn) = await FifoQueueFor(ctx, name, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        // Positive controls: a mutable FIFO attribute on each side accepts a write.
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topicArn, AttributeName = "ContentBasedDeduplication", AttributeValue = "true" });
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["ContentBasedDeduplication"] = "true" } });
        var tAttrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes;
        var qAttrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["All"] })).Attributes;
        Ensure(tAttrs.GetValueOrDefault("ContentBasedDeduplication") == "true",
            $"topic ContentBasedDeduplication reads {Py.Repr(tAttrs.GetValueOrDefault("ContentBasedDeduplication"))}");
        Ensure(qAttrs.GetValueOrDefault("ContentBasedDeduplication") == "true",
            $"queue ContentBasedDeduplication reads {Py.Repr(qAttrs.GetValueOrDefault("ContentBasedDeduplication"))}");

        var topicRefusal = await Refusal(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "FifoTopic", AttributeValue = "false",
        }));
        Ensure(topicRefusal == ("InvalidParameter", "Invalid parameter: FifoTopic: Modifying topic type is not supported"),
            $"turning the FIFO topic standard answered {Py.Repr(topicRefusal)}");
        var queueRefusal = await Refusal(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["FifoQueue"] = "false" },
        }));
        Ensure(queueRefusal == ("InvalidAttributeValue", "Invalid value for the parameter FifoQueue. Reason: Modifying queue type is not supported."),
            $"turning the FIFO queue standard answered {Py.Repr(queueRefusal)}");

        var tAfter = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes;
        var qAfter = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["All"] })).Attributes;
        Ensure(tAfter.GetValueOrDefault("FifoTopic") == "true", $"topic FifoTopic now {Py.Repr(tAfter.GetValueOrDefault("FifoTopic"))}");
        Ensure(qAfter.GetValueOrDefault("FifoQueue") == "true", $"queue FifoQueue now {Py.Repr(qAfter.GetValueOrDefault("FifoQueue"))}");

        // The topic still behaves as FIFO: a publish without a group is refused ...
        var noGroup = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "no group" }));
        Ensure(noGroup == ("InvalidParameter", "Invalid parameter: The MessageGroupId parameter is required for FIFO topics"),
            $"publish without MessageGroupId answered {Py.Repr(noGroup)}");
        // ... and a grouped one, deduplicated by content, reaches the queue with its group.
        var group = FidelityContext.UniqueName("grp-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "grouped", MessageGroupId = group });
        var msg = await ReceiveOne(ctx, url);
        Ensure(msg.Body == "grouped", $"queue received {Py.Repr(msg.Body)}, expected the grouped publish");
        var attributes = msg.Attributes ?? [];
        Ensure(attributes.GetValueOrDefault("MessageGroupId") == group,
            $"delivered MessageGroupId {Py.Repr(attributes.GetValueOrDefault("MessageGroupId"))}, expected {Py.Repr(group)}");
        Ensure(!string.IsNullOrEmpty(attributes.GetValueOrDefault("MessageDeduplicationId")),
            $"delivered message carries no MessageDeduplicationId: {Py.Repr(attributes)}");
    }

    /// <summary>A FIFO queue whose policy admits only <paramref name="topicArn"/>; returns (url, arn).</summary>
    private static async Task<(string Url, string Arn)> FifoQueueFor(FidelityContext ctx, string name, string topicArn)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = $"{name}.fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "false" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = await QueueArn(ctx, url);
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    private static async Task<Message> ReceiveOne(FidelityContext ctx, string url, double budgetS = 90.0)
    {
        var sqs = ctx.Sqs;
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5,
                MessageSystemAttributeNames = ["MessageGroupId", "MessageDeduplicationId"],
            })).Messages ?? [];
            if (batch.Count > 0)
            {
                Ensure(batch.Count == 1, $"expected one delivery, got {Py.Repr(batch.Select(m => m.Body).ToList())}");
                await sqs.DeleteMessageAsync(url, batch[0].ReceiptHandle);
                return batch[0];
            }
        }

        throw Fail($"no delivery to the FIFO queue within {budgetS}s");
    }
}
