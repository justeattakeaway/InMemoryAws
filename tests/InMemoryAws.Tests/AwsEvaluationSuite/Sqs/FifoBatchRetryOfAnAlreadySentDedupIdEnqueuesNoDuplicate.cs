// Translated from behavioral/sqs/check_fifo_batch_retry_of_an_already_sent_dedup_id_enqueues_no_duplicate.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Numerics;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-batch-retry-of-an-already-sent-dedup-id-enqueues-no-duplicate</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoBatchRetryOfAnAlreadySentDedupIdEnqueuesNoDuplicate
{
    private const string Check = "fifo-batch-retry-of-an-already-sent-dedup-id-enqueues-no-duplicate";
    private const string Missing = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// A SendMessage retried inside the 5-minute deduplication interval as a SendMessageBatch entry
    /// succeeds without enqueuing a second copy; a fresh entry in the same batch is delivered after it.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-batch-retry-of-an-already-sent-dedup-id-enqueues-no-duplicate")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-fretry-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), Missing));

        var runId = Guid.NewGuid().ToString("N")[..10];
        var group = $"orders-{runId}";
        var (originalBody, freshBody) = ($"order-{runId}", $"invoice-{runId}");
        var original = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url,
            MessageBody = originalBody,
            MessageGroupId = group,
            MessageDeduplicationId = $"order-{runId}",
        });

        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new()
                {
                    Id = "retry",
                    MessageBody = originalBody,
                    MessageGroupId = group,
                    MessageDeduplicationId = $"order-{runId}",
                },
                new()
                {
                    Id = "fresh",
                    MessageBody = freshBody,
                    MessageGroupId = group,
                    MessageDeduplicationId = $"invoice-{runId}",
                },
            ],
        });
        Ensure(batch.Failed is null or { Count: 0 },
            $"the batch refused entries: [{string.Join(", ", (batch.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var ok = (batch.Successful ?? []).ToDictionary(e => e.Id);
        Ensure(ok.Keys.Order(StringComparer.Ordinal).SequenceEqual(["fresh", "retry"]),
            $"successful batch entries were [{string.Join(", ", ok.Keys.Order(StringComparer.Ordinal))}]");
        Ensure(ok["retry"].MessageId == original.MessageId,
            "the retried entry must answer with the MessageId of the send it repeats; " +
            $"got a different id of length {ok["retry"].MessageId.Length}");
        Ensure(ok["fresh"].MessageId != original.MessageId,
            "the fresh entry answered with the original send's MessageId");
        Ensure(BigInteger.Parse(ok["fresh"].SequenceNumber) > BigInteger.Parse(original.SequenceNumber),
            $"fresh entry sequence '{ok["fresh"].SequenceNumber}' does not follow the original's '{original.SequenceNumber}'");

        // The group delivers in sequence order, so any copy of the retry would arrive before the
        // fresh message: draining up to the fresh message proves the copy absent.
        List<(string Body, string Id)> delivered = [];
        var deadline = FidelityTime.StartNew();
        var wait = Remaining(ctx, 45);
        while (!delivered.Any(d => d.Body == freshBody) && deadline.Elapsed.TotalSeconds < wait)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            foreach (var m in msgs)
            {
                delivered.Add((m.Body, m.MessageId));
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        var bodies = delivered.Select(d => d.Body).ToList();
        Ensure(bodies.SequenceEqual([originalBody, freshBody]),
            $"the group delivered [{string.Join(", ", bodies)}]; expected the original once, then the fresh message");
        Ensure(delivered.Select(d => d.Id).SequenceEqual([original.MessageId, ok["fresh"].MessageId]),
            "delivered messages do not carry the MessageIds their sends returned");

        var want = new Dictionary<string, string> { ["ApproximateNumberOfMessages"] = "0", ["ApproximateNumberOfMessagesNotVisible"] = "0" };
        Dictionary<string, string> counts = [];
        deadline = FidelityTime.StartNew();
        wait = Remaining(ctx, 60);
        while (deadline.Elapsed.TotalSeconds < wait)
        {
            counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. want.Keys.Order(StringComparer.Ordinal)] })).Attributes ?? [];
            if (SameCounts(counts, want))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(SameCounts(counts, want),
            $"queue counters after the drain were {{{string.Join(", ", counts)}}}, expected {{{string.Join(", ", want)}}}");
    }

    private static bool SameCounts(Dictionary<string, string> counts, Dictionary<string, string> want) =>
        counts.Count == want.Count && want.All(kv => counts.GetValueOrDefault(kv.Key) == kv.Value);

    /// <summary>Seconds a wait may take: <paramref name="capS"/>, or less when the runner has less time left.</summary>
    private static double Remaining(FidelityContext ctx, double capS) =>
        Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0));

    /// <summary>Run <paramref name="undo"/>; only the named not-found codes count as already gone.</summary>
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
