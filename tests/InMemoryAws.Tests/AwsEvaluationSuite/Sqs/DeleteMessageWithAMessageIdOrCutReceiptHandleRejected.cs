// Translated from behavioral/sqs/check_delete_message_with_a_message_id_or_cut_receipt_handle_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delete-message-with-a-message-id-or-cut-receipt-handle-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteMessageWithAMessageIdOrCutReceiptHandleRejected
{
    private const string Body = "kept-after-refused-deletes";

    /// <summary>
    /// DeleteMessage refuses a MessageId passed as the receipt handle, and the first half of a real
    /// receipt handle, as ReceiptHandleIsInvalid; the message survives both and its real handle works.
    /// </summary>
    [Test]
    [DisplayName("sqs.delete-message-with-a-message-id-or-cut-receipt-handle-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-behav-rh-") })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var messageId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = Body })).MessageId;
        var held = await TakeOne(sqs, url);
        Ensure(held is not null && held.MessageId == messageId, $"receive returned '{held?.MessageId}'");
        var handle = held!.ReceiptHandle;

        const string refusedWhat = "expected DeleteMessage to be refused, but it succeeded";
        var byId = await SqsFidelity.Refusal(() => sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = messageId }), refusedWhat);
        Ensure(byId == ("ReceiptHandleIsInvalid", "The input receipt handle is invalid."), $"a MessageId used as the receipt handle answered {byId}");

        // The refusal quotes the handle it was sent; grade the fixed wording on either side of it.
        var cut = handle[..(handle.Length / 2)];
        var (code, message) = await SqsFidelity.Refusal(() => sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = cut }), refusedWhat);
        Ensure(code == "ReceiptHandleIsInvalid", $"half of a real receipt handle answered '{code}'");
        Ensure(message.StartsWith("The input receipt handle \"", StringComparison.Ordinal)
            && message.EndsWith("\" is not a valid receipt handle.", StringComparison.Ordinal),
            $"half of a real receipt handle answered '{message}'");

        // The real handle still controls the message: release it and receive it again.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = 0 });
        var again = await TakeOne(sqs, url);
        Ensure(again is not null && again.MessageId == messageId, $"after two refused deletes the message was not received again: '{again?.MessageId}'");
        Ensure(again!.Body == Body, $"body came back as '{again.Body}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = again.ReceiptHandle });
    }

    /// <summary>One long-polled receive of a single message; an empty answer is returned as <see langword="null"/>.</summary>
    internal static async Task<Message?> TakeOne(AmazonSQSClient sqs, string url)
    {
        var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20 })).Messages ?? [];
        Ensure(messages.Count <= 1, $"asked for one message, received {messages.Count}");
        return messages.Count > 0 ? messages[0] : null;
    }
}
