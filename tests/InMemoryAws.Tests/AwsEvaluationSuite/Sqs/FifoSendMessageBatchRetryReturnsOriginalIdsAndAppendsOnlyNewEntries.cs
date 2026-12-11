// Translated from behavioral/sqs/check_fifo_send_message_batch_retry_returns_original_ids_and_appends_only_new_entries.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Numerics;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-send-message-batch-retry-returns-original-ids-and-appends-only-new-entries</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoSendMessageBatchRetryReturnsOriginalIdsAndAppendsOnlyNewEntries
{
    private const string Check = "fifo-send-message-batch-retry-returns-original-ids-and-appends-only-new-entries";
    private static readonly string[] GoneCodes = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];

    /// <summary>
    /// Resending a FIFO SendMessageBatch with one entry added reports the original MessageId and
    /// SequenceNumber for the already-accepted entries, and the group gains only the new message.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-send-message-batch-retry-returns-original-ids-and-appends-only-new-entries")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-batchretry-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), GoneCodes));

        var lines = new[] { "alpha", "beta", "gamma" }.ToDictionary(k => k, k => $"line-{k}-{name}");

        SendMessageBatchRequestEntry Entry(string entryId, string key) => new()
        {
            Id = entryId, MessageBody = lines[key], MessageGroupId = "ledger", MessageDeduplicationId = $"dd-{key}",
        };

        var original = ById(await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = [Entry("e1", "alpha"), Entry("e2", "beta")],
        }));
        Ensure(original.Keys.ToHashSet().SetEquals(["e1", "e2"]),
            $"first batch answered entries [{string.Join(", ", original.Keys.Order(StringComparer.Ordinal))}]");

        var retry = ById(await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [Entry("r1", "alpha"), Entry("r2", "beta"), Entry("r3", "gamma")],
        }));
        Ensure(retry.Keys.ToHashSet().SetEquals(["r1", "r2", "r3"]),
            $"retry batch answered entries [{string.Join(", ", retry.Keys.Order(StringComparer.Ordinal))}]");

        foreach (var (newId, oldId) in new[] { ("r1", "e1"), ("r2", "e2") })
        {
            foreach (var (field, read) in new (string, Func<SendMessageBatchResultEntry, string>)[]
                     {
                         ("MessageId", e => e.MessageId), ("SequenceNumber", e => e.SequenceNumber),
                     })
            {
                Ensure(read(retry[newId]) == read(original[oldId]),
                    $"retried entry {newId} {field} '{read(retry[newId])}' != the first batch's '{read(original[oldId])}'");
            }
        }

        Ensure(!original.Values.Select(e => e.MessageId).Contains(retry["r3"].MessageId),
            "the new entry reused a MessageId of an earlier message");
        Ensure(BigInteger.Parse(retry["r3"].SequenceNumber) > BigInteger.Parse(original["e2"].SequenceNumber),
            $"new entry SequenceNumber '{retry["r3"].SequenceNumber}' is not after the last " +
            $"accepted one '{original["e2"].SequenceNumber}'");

        string[] want = [lines["alpha"], lines["beta"], lines["gamma"]];
        var got = await TakeEverything(sqs, url);
        Ensure(got.SequenceEqual(want), $"queue delivered [{string.Join(", ", got)}], expected each line once in order [{string.Join(", ", want)}]");
    }

    private static Dictionary<string, SendMessageBatchResultEntry> ById(SendMessageBatchResponse resp)
    {
        var failed = resp.Failed ?? [];
        Ensure(failed.Count == 0, $"batch reported failed entries: [{string.Join(", ", failed.Select(f => (f.Id, f.Code, f.Message)))}]");
        return (resp.Successful ?? []).ToDictionary(e => e.Id);
    }

    /// <summary>Bodies received (and deleted) in order, stopping after two empty long polls in a row.</summary>
    private static async Task<List<string>> TakeEverything(AmazonSQSClient sqs, string url, double budgetS = 60.0)
    {
        List<string> bodies = [];
        var emptyPolls = 0;
        var deadline = FidelityTime.StartNew();
        while (emptyPolls < 2)
        {
            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"still receiving after {budgetS}s: [{string.Join(", ", bodies)}]");
            }

            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            if (msgs.Count == 0)
            {
                emptyPolls++;
                continue;
            }

            emptyPolls = 0;
            foreach (var msg in msgs)
            {
                bodies.Add(msg.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return bodies;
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
