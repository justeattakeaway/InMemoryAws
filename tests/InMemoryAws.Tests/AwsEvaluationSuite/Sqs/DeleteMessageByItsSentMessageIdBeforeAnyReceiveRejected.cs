// Translated from behavioral/sqs/check_delete_message_by_its_sent_message_id_before_any_receive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delete-message-by-its-sent-message-id-before-any-receive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteMessageByItsSentMessageIdBeforeAnyReceiveRejected
{
    private const string Check = "delete-message-by-its-sent-message-id-before-any-receive-rejected";

    /// <summary>
    /// A message is deleted only by a receipt handle a receive issued: the MessageId SendMessage
    /// returned is refused by DeleteMessage and DeleteMessageBatch, and the message stays unreceived.
    /// </summary>
    [Test]
    [DisplayName("sqs.delete-message-by-its-sent-message-id-before-any-receive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-delbyid-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var messageId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "sent-not-received" })).MessageId;
        await CountsReach(sqs, url, ("1", "0"));

        var got = await Refusal(() => sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = messageId }));
        Ensure(got == ("ReceiptHandleIsInvalid", "The input receipt handle is invalid."), $"DeleteMessage with the MessageId as its handle answered {got}");

        var batch = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = url, Entries = [new DeleteMessageBatchRequestEntry { Id = "by-message-id", ReceiptHandle = messageId }],
        });
        Ensure((batch.Successful ?? []).Count == 0, $"batch delete reported success: [{string.Join(", ", (batch.Successful ?? []).Select(s => s.Id))}]");
        var failed = (batch.Failed ?? []).Select(f => (f.Id, f.Code, f.SenderFault)).ToList();
        Ensure(failed.SequenceEqual([("by-message-id", "ReceiptHandleIsInvalid", (bool?)true)]),
            $"batch delete by MessageId failed as [{string.Join(", ", failed)}]");

        // The message was neither deleted nor delivered by those calls.
        var held = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 20,
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        })).Messages ?? [];
        var seen = held.Select(m => (m.MessageId, m.Body)).ToList();
        Ensure(seen.SequenceEqual([(messageId, "sent-not-received")]),
            $"the first receive after the refused deletes returned [{string.Join(", ", seen)}]");
        var count = held[0].Attributes["ApproximateReceiveCount"];
        Ensure(count == "1", $"first receive reported ApproximateReceiveCount '{count}'");
        var handle = held[0].ReceiptHandle;
        Ensure(handle != messageId, "the receipt handle a receive issued equals the MessageId");

        // Control: the handle the receive issued deletes it.
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = handle });
        await CountsReach(sqs, url, ("0", "0"));
        var after = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        Ensure(after.Count == 0, $"a deleted message came back: [{string.Join(", ", after.Select(m => m.MessageId))}]");
    }

    /// <summary>``(code, message)`` of the ClientError ``fn`` raises; a success raises naming its result.</summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"expected DeleteMessage to be refused, it returned {result}");
    }

    private static async Task<(string, string)> Counts(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
    }

    private static async Task CountsReach(AmazonSQSClient sqs, string url, (string, string) want, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var seen = await Counts(sqs, url);
            if (seen == want)
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"(visible, in flight) stayed {seen}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
