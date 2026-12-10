// Translated from behavioral/sqs/check_standard_queue_batch_entry_with_deduplication_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-batch-entry-with-deduplication-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueBatchEntryWithDeduplicationIdRejected
{
    private const string Check = "standard-queue-batch-entry-with-deduplication-id-rejected";
    private const string MissingQueue = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Token = "order-7731-attempt-1";

    /// <summary>
    /// On a standard queue a SendMessageBatch entry carrying MessageDeduplicationId fails alone as a
    /// sender fault and is never enqueued, while its siblings, one with a MessageGroupId, are delivered;
    /// the same entry without the id is then accepted and delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatchRequestEntry.html
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-batch-entry-with-deduplication-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sqs-bdedup-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(DropOnCleanup(sqs, url));

        var answer = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "plain", MessageBody = "batch-plain" },
                new() { Id = "dedup", MessageBody = "batch-dedup", MessageDeduplicationId = Token },
                new() { Id = "tenant", MessageBody = "batch-tenant", MessageGroupId = "tenant-a" },
            ],
        });
        var accepted = (answer.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(accepted.SequenceEqual(["plain", "tenant"]),
            $"only the entries without MessageDeduplicationId may succeed; Successful ids [{string.Join(", ", accepted)}]");
        var refused = (answer.Failed ?? []).Select(e => (e.Id, e.Code, e.Message, e.SenderFault)).ToList();
        // The batch entry carries the bare reason, without the single-call "Value ... Reason:" wrapper.
        (string, string, string, bool?)[] expected =
        [
            ("dedup", "InvalidParameterValue", "The request include parameter that is not valid for this queue type", true),
        ];
        Ensure(refused.SequenceEqual(expected),
            $"the deduplication-id entry must fail alone as [{string.Join(", ", expected)}], got [{string.Join(", ", refused)}]");

        var (latency, seen) = await Collect(sqs, url, ["batch-plain", "batch-tenant"]);
        seen.AddRange(await QuietWindow(sqs, url, latency));
        Ensure(seen.ToHashSet().SetEquals(["batch-plain", "batch-tenant"]),
            $"only the two accepted entries may be delivered, saw [{string.Join(", ", seen.Order(StringComparer.Ordinal))}]");

        var retry = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = [new() { Id = "dedup", MessageBody = "batch-dedup" }],
        });
        Ensure((retry.Successful ?? []).Select(e => e.Id).SequenceEqual(["dedup"]) && retry.Failed is null or { Count: 0 },
            $"the entry without MessageDeduplicationId must be accepted, got Successful [{string.Join(", ", (retry.Successful ?? []).Select(e => e.Id))}], " +
            $"Failed [{string.Join(", ", (retry.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var (_, delivered) = await Collect(sqs, url, ["batch-dedup"]);
        Ensure(delivered.ToHashSet().IsSubsetOf(["batch-dedup", "batch-plain", "batch-tenant"]),
            $"the queue delivered a body it never accepted: [{string.Join(", ", delivered.Order(StringComparer.Ordinal))}]");
    }

    /// <summary>DeleteQueue for <paramref name="url"/>; only the queue's own not-found code counts as already gone.</summary>
    private static Func<Task> DropOnCleanup(AmazonSQSClient sqs, string url)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(() => sqs.DeleteQueueAsync(url));
            if (error is not null && error.Code != MissingQueue)
            {
                throw error.Exception;
            }
        };

    /// <summary>One short receive; every message returned is deleted and its body kept.</summary>
    private static async Task<List<string>> Pull(AmazonSQSClient sqs, string url)
    {
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        List<string> bodies = [];
        foreach (var msg in got.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            bodies.Add(msg.Body);
        }

        return bodies;
    }

    /// <summary>(seconds until every body in <paramref name="wanted"/> arrived, every body seen on the way).</summary>
    private static async Task<(double, List<string>)> Collect(AmazonSQSClient sqs, string url, HashSet<string> wanted, double budgetS = 60.0)
    {
        var began = FidelityTime.StartNew();
        List<string> seen = [];
        while (!wanted.IsSubsetOf(seen))
        {
            if (began.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"after {budgetS}s only [{string.Join(", ", seen.Order(StringComparer.Ordinal))}] arrived of [{string.Join(", ", wanted.Order(StringComparer.Ordinal))}]");
            }

            seen.AddRange(await Pull(sqs, url));
        }

        return (began.Elapsed.TotalSeconds, seen);
    }

    /// <summary>Bodies delivered over max(10 s, 3 x the measured delivery latency).</summary>
    private static async Task<List<string>> QuietWindow(AmazonSQSClient sqs, string url, double latencyS)
    {
        var end = FidelityTime.StartNew();
        var window = Math.Max(10.0, 3 * latencyS);
        List<string> seen = [];
        while (end.Elapsed.TotalSeconds < window)
        {
            seen.AddRange(await Pull(sqs, url));
        }

        return seen;
    }
}
