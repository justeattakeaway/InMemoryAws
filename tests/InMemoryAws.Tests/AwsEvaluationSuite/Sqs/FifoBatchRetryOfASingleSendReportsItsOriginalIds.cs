// Translated from behavioral/sqs/check_fifo_batch_retry_of_a_single_send_reports_its_original_ids.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-batch-retry-of-a-single-send-reports-its-original-ids</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoBatchRetryOfASingleSendReportsItsOriginalIds
{
    private const string Check = "fifo-batch-retry-of-a-single-send-reports-its-original-ids";
    private static readonly string[] GoneCodes = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];

    /// <summary>
    /// A FIFO SendMessage retried as a SendMessageBatch entry with the same dedup id succeeds with
    /// the first send's MessageId and SequenceNumber, while a fresh-id sibling is enqueued; the queue
    /// then holds exactly the two distinct messages.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-batch-retry-of-a-single-send-reports-its-original-ids")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifo-retry-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "false" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), GoneCodes));

        const string firstBody = "order-placed-first", freshBody = "order-placed-second";
        var first = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = firstBody, MessageGroupId = "orders",
            MessageDeduplicationId = "dedup-original",
        });

        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "retry", MessageBody = firstBody, MessageGroupId = "orders", MessageDeduplicationId = "dedup-original" },
                new() { Id = "fresh", MessageBody = freshBody, MessageGroupId = "orders", MessageDeduplicationId = "dedup-fresh" },
            ],
        });
        Ensure(batch.Failed is null or { Count: 0 },
            $"batch reported failed entries: [{string.Join(", ", (batch.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var ok = (batch.Successful ?? []).ToDictionary(e => e.Id);
        Ensure(ok.Keys.ToHashSet().SetEquals(["retry", "fresh"]),
            $"successful entry ids were [{string.Join(", ", ok.Keys.Order(StringComparer.Ordinal))}]");

        var (retry, fresh) = (ok["retry"], ok["fresh"]);
        Ensure(retry.MessageId == first.MessageId,
            "the retried entry reported a MessageId other than the original send's " +
            $"(equal={retry.MessageId == first.MessageId})");
        Ensure(retry.SequenceNumber == first.SequenceNumber,
            $"retried entry SequenceNumber '{retry.SequenceNumber}' != original '{first.SequenceNumber}'");
        var wantMd5 = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(firstBody)));
        Ensure(retry.MD5OfMessageBody == wantMd5,
            $"retried entry MD5OfMessageBody '{retry.MD5OfMessageBody}' != '{wantMd5}'");
        Ensure(fresh.MessageId != first.MessageId, "the fresh entry reused the original MessageId");
        Ensure(BigInteger.Parse(fresh.SequenceNumber) > BigInteger.Parse(first.SequenceNumber),
            $"fresh SequenceNumber '{fresh.SequenceNumber}' is not after the original '{first.SequenceNumber}'");

        var got = await Drain(sqs, url, want: 2);
        var byId = got.ToDictionary(m => m.MessageId, m => m.Body);
        var expected = new Dictionary<string, string> { [first.MessageId] = firstBody, [fresh.MessageId] = freshBody };
        Ensure(byId.Count == expected.Count && expected.All(kv => byId.GetValueOrDefault(kv.Key) == kv.Value),
            $"queue delivered {got.Count} message(s) with bodies [{string.Join(", ", byId.Values.Order(StringComparer.Ordinal))}]; " +
            $"expected exactly [{firstBody}, {freshBody}]");
    }

    /// <summary>Receive and delete until <paramref name="want"/> distinct messages arrived, then one more empty poll.</summary>
    private static async Task<List<Message>> Drain(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
    {
        var seen = new Dictionary<string, Message>();
        var deadline = FidelityTime.StartNew();
        while (seen.Count < want && deadline.Elapsed.TotalSeconds < budgetS)
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
            foreach (var m in resp.Messages ?? [])
            {
                seen.TryAdd(m.MessageId, m);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        var extra = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        foreach (var m in extra.Messages ?? [])
        {
            seen.TryAdd(m.MessageId, m);
        }

        return [.. seen.Values];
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
