// Translated from behavioral/sqs/check_fifo_batch_entry_without_dedup_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-batch-entry-without-dedup-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoBatchEntryWithoutDedupIdRejected
{
    private const string Check = "fifo-batch-entry-without-dedup-id-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string NoDedup =
        "The queue should either have ContentBasedDeduplication enabled or MessageDeduplicationId " +
        "provided explicitly";

    /// <summary>
    /// On a FIFO queue without content-based dedup, a SendMessageBatch whose one entry lacks a
    /// MessageDeduplicationId is refused whole and enqueues none of its entries.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatchRequestEntry.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-batch-entry-without-dedup-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifo-nodd-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), Gone));

        var got = await Refusal(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = Entries("broken", dropDedupOn: "e1"),
        }));
        Ensure(got == ("InvalidParameterValue", NoDedup),
            $"batch with one dedup-less entry answered {got}, expected {("InvalidParameterValue", NoDedup)}");

        var seen = await VisibleBodies(sqs, url);
        Ensure(seen.Count == 0, $"the refused batch enqueued [{string.Join(", ", seen)}]");

        var control = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = Entries("whole") });
        Ensure(control.Failed is null or { Count: 0 },
            $"complete batch failed [{string.Join(", ", (control.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var ids = (control.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["e0", "e1", "e2"]), $"complete batch Successful ids [{string.Join(", ", ids)}]");
        seen = await Consume(sqs, url, 3);
        Ensure(seen.SequenceEqual(Enumerable.Range(0, 3).Select(i => $"whole item {i}")),
            $"after the complete batch the queue delivered [{string.Join(", ", seen)}], expected its three items in order");
        var tail = await VisibleBodies(sqs, url);
        Ensure(tail.Count == 0, $"after the complete batch drained, the queue still held [{string.Join(", ", tail)}]");
    }

    private static List<SendMessageBatchRequestEntry> Entries(string tag, string? dropDedupOn = null)
    {
        List<SendMessageBatchRequestEntry> entries = [];
        for (var i = 0; i < 3; i++)
        {
            var entry = new SendMessageBatchRequestEntry
            {
                Id = $"e{i}", MessageBody = $"{tag} item {i}", MessageGroupId = "items",
                MessageDeduplicationId = $"{tag}-{i}",
            };
            if (entry.Id == dropDedupOn)
            {
                entry.MessageDeduplicationId = null;
            }

            entries.Add(entry);
        }

        return entries;
    }

    /// <summary>Bodies one long poll hands out, each made visible again at once.</summary>
    private static async Task<List<string>> VisibleBodies(AmazonSQSClient sqs, string url)
    {
        List<string> bodies = [];
        foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
        {
            bodies.Add(msg.Body);
            await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle, VisibilityTimeout = 0 });
        }

        return bodies;
    }

    /// <summary>Bodies in delivery order, deleting each, until <paramref name="want"/> arrived or the budget runs out.</summary>
    private static async Task<List<string>> Consume(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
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

    /// <summary>(code, message) of the error <paramref name="fn"/> raises; a success fails the check.</summary>
    private static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message ?? "");
        }

        throw Fail($"expected the request to be refused, but it answered {result}");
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
