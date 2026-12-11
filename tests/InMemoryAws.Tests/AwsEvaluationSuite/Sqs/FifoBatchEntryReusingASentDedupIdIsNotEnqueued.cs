// Translated from behavioral/sqs/check_fifo_batch_entry_reusing_a_sent_dedup_id_is_not_enqueued.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-batch-entry-reusing-a-sent-dedup-id-is-not-enqueued</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoBatchEntryReusingASentDedupIdIsNotEnqueued
{
    private const string Check = "fifo-batch-entry-reusing-a-sent-dedup-id-is-not-enqueued";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// SendMessage and SendMessageBatch share one FIFO dedup space: a batch entry reusing an id a
    /// single send already claimed succeeds with that send's MessageId and is never delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatchRequestEntry.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-batch-entry-reusing-a-sent-dedup-id-is-not-enqueued")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifo-xop-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), Gone));

        var single = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "ledger entry one", MessageGroupId = "ledger",
            MessageDeduplicationId = "entry-1",
        });

        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "replay", MessageBody = "ledger entry one, resent", MessageGroupId = "ledger", MessageDeduplicationId = "entry-1" },
                new() { Id = "fresh", MessageBody = "ledger entry two", MessageGroupId = "ledger", MessageDeduplicationId = "entry-2" },
            ],
        });
        Ensure(batch.Failed is null or { Count: 0 },
            $"batch reported failures [{string.Join(", ", (batch.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var ok = (batch.Successful ?? []).ToDictionary(e => e.Id);
        Ensure(ok.Keys.Order(StringComparer.Ordinal).SequenceEqual(["fresh", "replay"]),
            $"Successful ids [{string.Join(", ", ok.Keys.Order(StringComparer.Ordinal))}], expected both");

        Ensure(ok["replay"].MessageId == single.MessageId,
            $"replayed batch entry got MessageId '{ok["replay"].MessageId}', expected the single send's '{single.MessageId}'");
        Ensure(ok["replay"].SequenceNumber == single.SequenceNumber,
            $"replayed batch entry got SequenceNumber '{ok["replay"].SequenceNumber}', expected '{single.SequenceNumber}'");
        Ensure(ok["fresh"].MessageId != single.MessageId,
            "a batch entry with a new dedup id reused the single send's MessageId");
        Ensure(System.Numerics.BigInteger.Parse(ok["fresh"].SequenceNumber) > System.Numerics.BigInteger.Parse(single.SequenceNumber),
            $"fresh entry SequenceNumber '{ok["fresh"].SequenceNumber}' is not after '{single.SequenceNumber}'");

        var bodies = await ConsumeInOrder(sqs, url, 2);
        Ensure(bodies.SequenceEqual(["ledger entry one", "ledger entry two"]),
            $"delivered [{string.Join(", ", bodies)}], expected the single send's body then the fresh entry's");
        var tail = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(tail.Count == 0,
            $"after both deliveries a long poll returned [{string.Join(", ", tail.Select(m => m.Body))}]; the replayed batch " +
            "entry must not be enqueued");
    }

    /// <summary>Bodies of one FIFO group in delivery order, deleting each before asking for the next.</summary>
    private static async Task<List<string>> ConsumeInOrder(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
    {
        List<string> bodies = [];
        var deadline = FidelityTime.StartNew();
        while (bodies.Count < want && deadline.Elapsed.TotalSeconds < budgetS)
        {
            foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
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
