// Translated from behavioral/sqs/check_delete_message_batch_with_both_receipt_handles_of_one_message_removes_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delete-message-batch-with-both-receipt-handles-of-one-message-removes-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteMessageBatchWithBothReceiptHandlesOfOneMessageRemovesIt
{
    private const string Check = "delete-message-batch-with-both-receipt-handles-of-one-message-removes-it";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// A DeleteMessageBatch naming both the stale and the newest receipt handle of one message
    /// succeeds for both entries and removes the message, so its newest handle no longer acts on it.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_DeleteMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.delete-message-batch-with-both-receipt-handles-of-one-message-removes-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-twohandles-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), Gone));

        var messageId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "one message, two receipts" })).MessageId;

        // Visibility 0 leaves the message visible, so the next receive delivers it again.
        var first = await ReceiveOne(sqs, url, messageId, 0, ctx);
        var second = await ReceiveOne(sqs, url, messageId, 120, ctx);
        Ensure(first.ReceiptHandle != second.ReceiptHandle,
            "two receives of one message returned the same receipt handle");
        Ensure((second.Attributes ?? []).GetValueOrDefault("ApproximateReceiveCount") == "2",
            "second delivery reported ApproximateReceiveCount " +
            $"'{(second.Attributes ?? []).GetValueOrDefault("ApproximateReceiveCount")}', expected '2'");

        // The newest handle changes visibility while the message is in flight, before any delete.
        var refused = await FidelityContext.CaptureError(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = second.ReceiptHandle, VisibilityTimeout = 120,
        }));
        if (refused is not null)
        {
            throw Fail($"ChangeMessageVisibility on the live newest handle was refused: {refused.Code} '{refused.Message}'");
        }

        var output = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "stale", ReceiptHandle = first.ReceiptHandle },
                new() { Id = "newest", ReceiptHandle = second.ReceiptHandle },
            ],
        });
        var ok = (output.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        var failed = output.Failed ?? [];
        Ensure(ok.SequenceEqual(["newest", "stale"]) && failed.Count == 0,
            $"batch delete answered Successful [{string.Join(", ", ok)}], Failed " +
            $"[{string.Join(", ", failed.Select(f => (f.Id, f.Code, f.Message)))}]; expected both entries to succeed");

        var (code, message) = await VisibilityRefusal(sqs, url, second.ReceiptHandle);
        // The handle sits between the fixed prefix and the fixed reason and is not matched.
        const string reason =
            " for parameter ReceiptHandle is invalid. " +
            "Reason: Message does not exist or is not available for visibility timeout change.";
        Ensure(code == "InvalidParameterValue" && message.StartsWith("Value ", StringComparison.Ordinal) && message.EndsWith(reason, StringComparison.Ordinal),
            $"ChangeMessageVisibility on the deleted message answered '{code}' '{message}'");

        var deadline = FidelityTime.StartNew();
        var wait = WaitS(ctx, 90.0);
        string[] names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. names] })).Attributes ?? [];
            var counts = (attrs.GetValueOrDefault(names[0]), attrs.GetValueOrDefault(names[1]));
            if (counts == ("0", "0"))
            {
                break;
            }

            if (deadline.Elapsed.TotalSeconds > wait)
            {
                throw Fail($"queue counters never reached (visible 0, in flight 0): {counts}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>A wait bounded by the runner's remaining time so it fails with its own message.</summary>
    private static double WaitS(FidelityContext ctx, double capS) =>
        Math.Max(5.0, Math.Min(capS, ctx.TimeLeftSeconds - 10.0));

    /// <summary>Receive until <paramref name="messageId"/> arrives, hiding it for <paramref name="visibility"/> seconds.</summary>
    private static async Task<Message> ReceiveOne(AmazonSQSClient sqs, string url, string messageId, int visibility, FidelityContext ctx)
    {
        var deadline = FidelityTime.StartNew();
        var wait = WaitS(ctx, 40.0);
        while (deadline.Elapsed.TotalSeconds < wait)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2,
                VisibilityTimeout = visibility, MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages ?? [];
            if (got.Count > 0 && got[0].MessageId == messageId)
            {
                return got[0];
            }
        }

        throw Fail($"the sent message was not received within the wait (visibility {visibility})");
    }

    /// <summary>(code, message) of ChangeMessageVisibility on <paramref name="handle"/>; an acceptance fails.</summary>
    private static async Task<(string? Code, string Message)> VisibilityRefusal(AmazonSQSClient sqs, string url, string handle)
    {
        var error = await FidelityContext.CaptureError(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = 0,
        }));
        if (error is not null)
        {
            return (error.Code, error.Message ?? "");
        }

        throw Fail("the newest receipt handle still changes visibility after the batch delete");
    }

    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
}
