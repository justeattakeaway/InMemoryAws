// Translated from behavioral/sqs/check_fifo_batch_entry_without_deduplication_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-batch-entry-without-deduplication-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoBatchEntryWithoutDeduplicationIdRejected
{
    private const string Check = "fifo-batch-entry-without-deduplication-id-rejected";

    private static readonly (string, string) Want = (
        "InvalidParameterValue",
        "The queue should either have ContentBasedDeduplication enabled or MessageDeduplicationId " +
        "provided explicitly");

    /// <summary>
    /// On a FIFO queue without content-based deduplication, one SendMessageBatch entry lacking
    /// MessageDeduplicationId refuses the whole batch and enqueues nothing; with the id it all lands.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatchRequestEntry.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-batch-entry-without-deduplication-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var nonce = Guid.NewGuid().ToString("N")[..10];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sqs-fifonodedup-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "false" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(GoneOk(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var bodies = Enumerable.Range(0, 3).Select(i => $"step-{i}-{nonce}").ToList();

        List<SendMessageBatchRequestEntry> Entries(bool dropMiddleId)
        {
            List<SendMessageBatchRequestEntry> output = [];
            for (var i = 0; i < bodies.Count; i++)
            {
                var e = new SendMessageBatchRequestEntry { Id = $"e{i}", MessageBody = bodies[i], MessageGroupId = "orders" };
                if (!(dropMiddleId && i == 1))
                {
                    e.MessageDeduplicationId = $"{nonce}-{i}";
                }

                output.Add(e);
            }

            return output;
        }

        var got = await Refusal(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = Entries(true) }));
        Ensure(got == Want, $"a batch with one id-less entry should be refused with {Want}, got {got}");

        // Independent read: neither the id-less entry nor its valid siblings were enqueued.
        var leaked = await DrainInOrder(sqs, url, 0, budgetS: 30.0);
        Ensure(leaked.Count == 0, $"the refused batch must enqueue nothing, yet the queue held [{string.Join(", ", leaked)}]");

        // Legal neighbour: the same batch with the missing id supplied is accepted whole, in order.
        var ok = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = Entries(false) });
        Ensure((ok.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).SequenceEqual(["e0", "e1", "e2"]) && ok.Failed is null or { Count: 0 },
            $"the batch with every deduplication id should be accepted whole, got Successful [{string.Join(", ", (ok.Successful ?? []).Select(e => e.Id))}], " +
            $"Failed [{string.Join(", ", (ok.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var delivered = await DrainInOrder(sqs, url, 3, budgetS: 60.0);
        Ensure(delivered.SequenceEqual(bodies),
            $"the accepted batch should arrive once each in entry order, got [{string.Join(", ", delivered)}]");
    }

    /// <summary>Receive and delete one group's messages until <paramref name="want"/> arrive and two polls come back empty.</summary>
    private static async Task<List<string>> DrainInOrder(AmazonSQSClient sqs, string url, int want, double budgetS)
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

    /// <summary>(code, message) of the request-level error <paramref name="call"/> raises; acceptance fails the check.</summary>
    private static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code, error.Message ?? "");
        }

        throw Fail($"the batch was accepted at the request level: {answer}");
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
