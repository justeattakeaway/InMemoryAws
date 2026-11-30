// Translated from behavioral/sns__sqs/check_fifo_topic_standard_queue_subscriber_gets_no_message_group_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-standard-queue-subscriber-gets-no-message-group-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicStandardQueueSubscriberGetsNoMessageGroupId
{
    private const string Check = "fifo-topic-standard-queue-subscriber-gets-no-message-group-id";

    /// <summary>
    /// One FIFO-topic publish reaches a FIFO queue carrying its MessageGroupId, and reaches a
    /// standard queue subscribed to the same topic with the same body but no MessageGroupId.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-standard-queue-subscriber-gets-no-message-group-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-xsvc-grpid-", Check, fifo: true, attributes: new() { ["ContentBasedDeduplication"] = "true" });

        var (fifoUrl, fifoArn) = await CreateQueue(ctx, "sim2real-xsvc-grpid-q-", Check, topic, fifo: true);
        var (stdUrl, stdArn) = await CreateQueue(ctx, "sim2real-xsvc-grpid-q-", Check, topic);
        foreach (var arn in new[] { fifoArn, stdArn })
        {
            await Subscribe(ctx, topic, arn, new() { ["RawMessageDelivery"] = "true" });
        }

        var group = $"orders-{Guid.NewGuid().ToString("N")[..12]}";
        var payload = $"grouped-{Guid.NewGuid()}";
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = payload, MessageGroupId = group });

        var fifoMsg = await FirstMessage(ctx, fifoUrl, "FIFO");
        var fifoSeen = (fifoMsg.Body, (fifoMsg.Attributes ?? []).GetValueOrDefault("MessageGroupId"));
        Ensure(fifoSeen == (payload, group), $"the FIFO queue got (body, MessageGroupId) {Py.Repr(fifoSeen)}, expected {Py.Repr((payload, group))}");

        var stdMsg = await FirstMessage(ctx, stdUrl, "standard");
        Ensure(stdMsg.Body == payload, $"the standard queue got body {Py.Repr(stdMsg.Body)}");
        var stdAttrs = stdMsg.Attributes ?? [];
        Ensure(stdAttrs.ContainsKey("SentTimestamp"),
            $"the standard queue returned no system attributes for All: {Py.Repr(stdAttrs.Keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(!stdAttrs.ContainsKey("MessageGroupId"),
            $"the standard queue message carries MessageGroupId {Py.Repr(stdAttrs.GetValueOrDefault("MessageGroupId"))}");
    }

    /// <summary>The first message the queue hands out, with every system attribute, within 90 s.</summary>
    private static async Task<Message> FirstMessage(FidelityContext ctx, string url, string kind)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(90))
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }
        }

        throw Fail($"no message reached the {kind} queue within 90 s");
    }
}
