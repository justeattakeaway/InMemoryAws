// Translated from behavioral/sqs/check_standard_queue_batch_entry_with_deduplication_id_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-batch-entry-with-deduplication-id-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueBatchEntryWithDeduplicationIdFailsAloneRejected
{
    private const string Check = "standard-queue-batch-entry-with-deduplication-id-fails-alone-rejected";
    private const string DedupToken = "only-fifo-queues-take-this";

    // The batch entry's message names neither the parameter nor the value, unlike SendMessage's.
    private const string WantFailedMessage = "The request include parameter that is not valid for this queue type";

    /// <summary>
    /// On a standard queue, a SendMessageBatch entry carrying MessageDeduplicationId fails on its own
    /// with InvalidParameterValue while its siblings are enqueued; the same entry without it lands.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-batch-entry-with-deduplication-id-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var nonce = Guid.NewGuid().ToString("N")[..10];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sqs-stddedup-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(GoneOk(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var (first, carrier, last) = ($"first-{nonce}", $"carrier-{nonce}", $"last-{nonce}");
        var resp = await Batch(sqs, url,
        [
            new() { Id = "first", MessageBody = first },
            new() { Id = "carrier", MessageBody = carrier, MessageDeduplicationId = DedupToken },
            new() { Id = "last", MessageBody = last },
        ]);
        var landed = (resp.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(landed.SequenceEqual(["first", "last"]),
            $"the two plain entries should succeed and only they; Successful ids were [{string.Join(", ", landed)}]");
        var failed = (resp.Failed ?? []).Select(f => (f.Id, f.Code, f.Message, f.SenderFault)).ToList();
        (string, string, string, bool?)[] wantFailed = [("carrier", "InvalidParameterValue", WantFailedMessage, true)];
        Ensure(failed.SequenceEqual(wantFailed),
            "the entry with a deduplication id should fail alone as a sender fault; Failed was " +
            $"[{string.Join(", ", failed)}]");

        // Independent read: only the siblings reached the queue.
        var seen = await Collect(sqs, url, 2, budgetS: 60.0);
        Ensure(seen.Order(StringComparer.Ordinal).SequenceEqual(new[] { first, last }.Order(StringComparer.Ordinal)),
            $"the queue should hold exactly the two accepted bodies, got [{string.Join(", ", seen)}]");

        // Legal neighbour: the identical entry minus the deduplication id is accepted and delivered.
        var again = await Batch(sqs, url, [new() { Id = "carrier", MessageBody = carrier }]);
        Ensure((again.Successful ?? []).Select(e => e.Id).SequenceEqual(["carrier"]) && again.Failed is null or { Count: 0 },
            $"the entry without MessageDeduplicationId should be accepted, got Successful [{string.Join(", ", (again.Successful ?? []).Select(e => e.Id))}], " +
            $"Failed [{string.Join(", ", (again.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var delivered = await Collect(sqs, url, 1, budgetS: 60.0);
        Ensure(delivered.SequenceEqual([carrier]),
            $"the accepted neighbour should be the only message delivered, got [{string.Join(", ", delivered)}]");
    }

    /// <summary>SendMessageBatch that answers 200; a request-level refusal fails the check, quoting it.</summary>
    private static async Task<SendMessageBatchResponse> Batch(AmazonSQSClient sqs, string url, List<SendMessageBatchRequestEntry> entries)
    {
        var (resp, error) = await FidelityContext.Capture(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries }));
        if (error is not null)
        {
            throw new FidelityAssertionException(
                $"SendMessageBatch was refused as a whole instead of per entry: {error}", error.Exception);
        }

        return resp!;
    }

    /// <summary>Receive and delete until <paramref name="want"/> bodies are seen and two further polls come back empty.</summary>
    private static async Task<List<string>> Collect(AmazonSQSClient sqs, string url, int want, double budgetS)
    {
        List<string> bodies = [];
        var quiet = 0;
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < budgetS && (bodies.Count < want || quiet < 2))
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            quiet = got.Count > 0 ? 0 : quiet + 1;
            foreach (var m in got)
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return bodies;
    }

    /// <summary>Wrap a delete so that only the queue's own not-found codes are swallowed.</summary>
    private static Func<Task> GoneOk(Func<Task> undo, params string[] notFound)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
}
