// Translated from behavioral/sqs/check_fifo_delete_message_batch_released_handle_entry_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-delete-message-batch-released-handle-entry-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoDeleteMessageBatchReleasedHandleEntryFailsAloneRejected
{
    private const string Check = "fifo-delete-message-batch-released-handle-entry-fails-alone-rejected";

    /// <summary>
    /// On a FIFO queue, a DeleteMessageBatch entry carrying a handle released before re-receive
    /// fails alone as expired at its own Id, while the live entry beside it deletes its message.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_DeleteMessageBatch.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/troubleshooting-api-errors.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-delete-message-batch-released-handle-entry-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-dmb-rel-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true", ["VisibilityTimeout"] = "120" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "reissued-body", MessageGroupId = "group-r" });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "settled-body", MessageGroupId = "group-s" });
        var first = await Collect(sqs, url, ["reissued-body", "settled-body"]);
        var staleHandle = first["reissued-body"].Handle;
        var liveHandle = first["settled-body"].Handle;

        // Release one message and receive it again, so its first handle is superseded.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = staleHandle, VisibilityTimeout = 0 });
        var again = await Collect(sqs, url, ["reissued-body"]);
        var (freshHandle, count) = again["reissued-body"];
        Ensure(count == "2", $"the released message came back with receive count '{count}', expected '2'");

        var resp = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [new() { Id = "superseded", ReceiptHandle = staleHandle }, new() { Id = "current", ReceiptHandle = liveHandle }],
        });
        var status = resp.HttpStatusCode;
        Ensure(status == HttpStatusCode.OK, $"a batch with one refused entry answered HTTP {(int)status}, expected 200");
        var ok = (resp.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ok.SequenceEqual(["current"]), $"Successful Ids {SqsFidelity.Repr(ok)}, expected ['current']");
        var rows = (resp.Failed ?? []).Select(e => (e.Id, e.Code, e.SenderFault, e.Message)).ToList();
        // A batch entry carries the bare reason, unlike the single call's InvalidParameterValue.
        (string, string, bool?, string)[] want = [("superseded", "ReceiptHandleIsInvalid", true, "The receipt handle has expired")];
        Ensure(rows.SequenceEqual(want), $"Failed rows [{string.Join(", ", rows)}], expected [{string.Join(", ", want)}]");

        // The refused entry deleted nothing: its message still answers to its current handle.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = freshHandle, VisibilityTimeout = 0 });
        var third = await Collect(sqs, url, ["reissued-body"]);
        Ensure(third["reissued-body"].Count == "3",
            $"the message behind the refused entry came back with receive count '{third["reissued-body"].Count}', expected '3'");

        // The accepted entry really deleted its message: its handle no longer changes visibility.
        var (code, message) = await SqsFidelity.Refusal(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = liveHandle, VisibilityTimeout = 0,
        }), "the call was expected to be refused");
        Ensure(code == "InvalidParameterValue", $"visibility change on the deleted message gave code '{code}', expected 'InvalidParameterValue'");
        // The message echoes the handle between a fixed prefix and the stable reason.
        Ensure(message.StartsWith("Value ", StringComparison.Ordinal) && message.EndsWith(
            " for parameter ReceiptHandle is invalid. Reason: Message does not exist or is not available for visibility timeout change.",
            StringComparison.Ordinal), $"visibility change on the deleted message gave message '{message}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = third["reissued-body"].Handle });
    }

    /// <summary>Receive until every body in <paramref name="wanted"/> arrived; body -> (receipt handle, receive count).</summary>
    private static async Task<Dictionary<string, (string Handle, string Count)>> Collect(AmazonSQSClient sqs, string url, HashSet<string> wanted, double budgetS = 60.0)
    {
        var found = new Dictionary<string, (string Handle, string Count)>();
        var deadline = FidelityTime.StartNew();
        while (!found.Keys.ToHashSet().SetEquals(wanted))
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages ?? [];
            foreach (var msg in batch)
            {
                found[msg.Body] = (msg.ReceiptHandle, msg.Attributes["ApproximateReceiveCount"]);
            }

            if (!found.Keys.ToHashSet().SetEquals(wanted) && deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"received {SqsFidelity.Repr(found.Keys.Order(StringComparer.Ordinal))} within {budgetS}s, wanted {SqsFidelity.Repr(wanted.Order(StringComparer.Ordinal))}");
            }
        }

        return found;
    }
}
