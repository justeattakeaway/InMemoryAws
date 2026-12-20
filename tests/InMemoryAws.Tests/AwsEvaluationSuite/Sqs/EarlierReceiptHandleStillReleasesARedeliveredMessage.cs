// Translated from behavioral/sqs/check_earlier_receipt_handle_still_releases_a_redelivered_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.earlier-receipt-handle-still-releases-a-redelivered-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class EarlierReceiptHandleStillReleasesARedeliveredMessage
{
    private const int HoldS = 120;

    /// <summary>
    /// On a standard queue the receipt handle from an earlier receive stays in force after the
    /// message is received again: a zero visibility change through it is accepted, not refused as
    /// MessageNotInflight, and releases the copy the later receiver holds, so it is received once more.
    /// </summary>
    [Test]
    [DisplayName("sqs.earlier-receipt-handle-still-releases-a-redelivered-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-stale-"),
            Attributes = new() { ["VisibilityTimeout"] = HoldS.ToString(System.Globalization.CultureInfo.InvariantCulture) },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "handed-between-consumers" })).MessageId;

        var first = await DeleteMessageWithAMessageIdOrCutReceiptHandleRejected.TakeOne(sqs, url);
        Ensure(first is not null && first.MessageId == sent, $"first receive returned '{first?.MessageId}'");
        var earlier = first!.ReceiptHandle;
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = earlier, VisibilityTimeout = 0 });

        var second = await DeleteMessageWithAMessageIdOrCutReceiptHandleRejected.TakeOne(sqs, url);
        Ensure(second is not null && second.MessageId == sent, $"the released message was not received again: got '{second?.MessageId}'");
        Ensure(second!.ReceiptHandle != earlier, "the second receive reused the first receipt handle");

        // The second receive hides the message for the queue's timeout; only the earlier handle can
        // make it visible again before that.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = earlier, VisibilityTimeout = 0 });

        var third = await DeleteMessageWithAMessageIdOrCutReceiptHandleRejected.TakeOne(sqs, url);
        Ensure(third is not null && third.MessageId == sent,
            $"a zero visibility change through the earlier handle left the message hidden: third receive returned '{third?.MessageId}'");
        Ensure(third!.Body == "handed-between-consumers", $"body came back as '{third.Body}'");

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = third.ReceiptHandle });
    }
}
