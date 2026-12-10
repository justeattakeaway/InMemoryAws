// Translated from behavioral/sqs/check_standard_queue_batch_entry_deduplication_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-batch-entry-deduplication-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueBatchEntryDeduplicationIdRejected
{
    private const string Check = "standard-queue-batch-entry-deduplication-id-rejected";
    private const string Token = "invoice-0091";

    // The batch entry's refusal carries only the reason, unlike the single-send refusal.
    private const string EntryRefusal = "The request include parameter that is not valid for this queue type";

    /// <summary>
    /// SendMessageBatch to a standard queue fails an entry carrying MessageDeduplicationId on its
    /// own, as a sender fault, while the entry beside it and the same entry without the id deliver.
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-batch-entry-deduplication-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-stdbatchdd-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var mixed = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "plain", MessageBody = "kept-plain" },
                new() { Id = "tokened", MessageBody = "refused-tokened", MessageDeduplicationId = Token },
            ],
        });
        var failed = mixed.Failed ?? [];
        Ensure(failed.Select(f => f.Id).SequenceEqual(["tokened"]),
            $"exactly the 'tokened' entry must fail; Failed was [{string.Join(", ", failed.Select(f => (f.Id, f.Code, f.Message)))}]");
        var got = (failed[0].Code, failed[0].Message);
        Ensure(got == ("InvalidParameterValue", EntryRefusal),
            $"expected ('InvalidParameterValue', '{EntryRefusal}'), got {got}");
        Ensure(failed[0].SenderFault == true,
            $"the refused entry must be a sender fault; SenderFault was {failed[0].SenderFault}");
        var kept = (mixed.Successful ?? []).Select(e => e.Id).ToList();
        Ensure(kept.SequenceEqual(["plain"]), $"the entry without the id must succeed alone; Successful ids [{string.Join(", ", kept)}]");

        // legal neighbour: the refused entry without its deduplication id
        var control = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = [new() { Id = "tokened", MessageBody = "accepted-untokened" }],
        });
        Ensure(control.Failed is null or { Count: 0 },
            $"the control entry failed: [{string.Join(", ", (control.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        Ensure((control.Successful ?? []).Select(e => e.Id).SequenceEqual(["tokened"]),
            $"the control entry must succeed; Successful was [{string.Join(", ", (control.Successful ?? []).Select(e => e.Id))}]");

        var bodies = (await Drain(sqs, url, 2)).Order(StringComparer.Ordinal).ToList();
        Ensure(bodies.SequenceEqual(["accepted-untokened", "kept-plain"]),
            "the queue must hold the surviving entry and the control, never the refused entry; " +
            $"received [{string.Join(", ", bodies)}]");
    }

    /// <summary>Bodies of one receive of up to ten messages, each deleted once read.</summary>
    private static async Task<List<string>> Receive(AmazonSQSClient sqs, string url)
    {
        List<string> bodies = [];
        foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
        {
            bodies.Add(m.Body);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return bodies;
    }

    /// <summary>
    /// Bodies received until <paramref name="want"/> arrived (at most 30 s), then over a hold window sized from
    /// how long the first arrival took, so an extra message is caught rather than left behind.
    /// </summary>
    private static async Task<List<string>> Drain(AmazonSQSClient sqs, string url, int want)
    {
        List<string> bodies = [];
        var started = FidelityTime.StartNew();
        double? firstAt = null;
        while (bodies.Count < want && started.Elapsed.TotalSeconds < 30)
        {
            var got = await Receive(sqs, url);
            if (got.Count > 0 && firstAt is null)
            {
                firstAt = started.Elapsed.TotalSeconds;
            }

            bodies.AddRange(got);
        }

        var hold = FidelityTime.StartNew();
        var window = Math.Max(10.0, 3 * (firstAt ?? 0.0));
        while (hold.Elapsed.TotalSeconds < window)
        {
            bodies.AddRange(await Receive(sqs, url));
        }

        return bodies;
    }

    /// <summary>A cleanup running <paramref name="undo"/> that returns only on the resource's own not-found codes.</summary>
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
