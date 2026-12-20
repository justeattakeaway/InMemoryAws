// Translated from behavioral/sqs/check_change_message_visibility_batch_deleted_message_entry_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.change-message-visibility-batch-deleted-message-entry-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChangeMessageVisibilityBatchDeletedMessageEntryFailsAloneRejected
{
    private const string Check = "change-message-visibility-batch-deleted-message-entry-fails-alone-rejected";

    /// <summary>
    /// A ChangeMessageVisibilityBatch entry whose message was already deleted fails alone at its Id
    /// as not available, while the entry beside it releases its message for redelivery.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ChangeMessageVisibilityBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.change-message-visibility-batch-deleted-message-entry-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-cmvb-del-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["VisibilityTimeout"] = "300" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "kept-body" });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "removed-body" });
        List<string> seen = [];
        var held = await Gather(sqs, url, ["kept-body", "removed-body"], seen);
        var keptHandle = held["kept-body"].Handle;
        var removedHandle = held["removed-body"].Handle;
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = removedHandle });

        var resp = await sqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "after-delete", ReceiptHandle = removedHandle, VisibilityTimeout = 0 },
                new() { Id = "in-flight", ReceiptHandle = keptHandle, VisibilityTimeout = 0 },
            ],
        });
        var status = resp.HttpStatusCode;
        Ensure(status == HttpStatusCode.OK, $"a batch with one refused entry answered HTTP {(int)status}, expected 200");
        var ok = (resp.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ok.SequenceEqual(["in-flight"]), $"Successful Ids {SqsFidelity.Repr(ok)}, expected ['in-flight']");
        var rows = (resp.Failed ?? []).Select(e => (e.Id, e.Code, e.SenderFault, e.Message)).ToList();
        // A batch entry carries the bare reason, unlike the single call's InvalidParameterValue.
        (string, string, bool?, string)[] want =
        [
            ("after-delete", "ReceiptHandleIsInvalid", true, "Message does not exist or is not available for visibility timeout change"),
        ];
        Ensure(rows.SequenceEqual(want), $"Failed rows [{string.Join(", ", rows)}], expected [{string.Join(", ", want)}]");

        // The accepted entry took effect: its message is back well before the queue's 300 s timeout.
        seen.Clear();
        var back = await Gather(sqs, url, ["kept-body"], seen);
        Ensure(back["kept-body"].Count == "2", $"the released message came back with receive count '{back["kept-body"].Count}', expected '2'");
        Ensure(!seen.Contains("removed-body"), $"the deleted message was received again: {SqsFidelity.Repr(seen)}");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = back["kept-body"].Handle });

        // Both messages are gone once the released one is deleted.
        await SqsFidelity.Poll(() => SqsFidelity.Counts(sqs, url), ("0", "0"), "queue depth (visible, in flight) stayed", 90);
    }

    /// <summary>
    /// Receive until every body in <paramref name="wanted"/> arrived, logging every body into <paramref name="seen"/>.
    /// Returns body -> (receipt handle, receive count) for the bodies received.
    /// </summary>
    private static async Task<Dictionary<string, (string Handle, string Count)>> Gather(
        AmazonSQSClient sqs, string url, HashSet<string> wanted, List<string> seen, double budgetS = 60.0)
    {
        var found = new Dictionary<string, (string Handle, string Count)>();
        var deadline = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(found.Keys))
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages ?? [];
            foreach (var msg in batch)
            {
                seen.Add(msg.Body);
                found[msg.Body] = (msg.ReceiptHandle, msg.Attributes["ApproximateReceiveCount"]);
            }

            if (!wanted.IsSubsetOf(found.Keys) && deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"received {SqsFidelity.Repr(found.Keys.Order(StringComparer.Ordinal))} within {budgetS}s, wanted {SqsFidelity.Repr(wanted.Order(StringComparer.Ordinal))}");
            }
        }

        return found;
    }
}
