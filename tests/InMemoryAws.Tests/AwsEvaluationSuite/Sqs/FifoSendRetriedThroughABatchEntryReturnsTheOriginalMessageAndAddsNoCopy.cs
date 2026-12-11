// Translated from behavioral/sqs/check_fifo_send_retried_through_a_batch_entry_returns_the_original_message_and_adds_no_copy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Numerics;
using System.Text.RegularExpressions;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-send-retried-through-a-batch-entry-returns-the-original-message-and-adds-no-copy</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class FifoSendRetriedThroughABatchEntryReturnsTheOriginalMessageAndAddsNoCopy
{
    private const string Check = "fifo-send-retried-through-a-batch-entry-returns-the-original-message-and-adds-no-copy";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A SendMessage retried within the deduplication interval as a SendMessageBatch entry succeeds
    /// with the original MessageId and SequenceNumber, and the queue holds no duplicate.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-send-retried-through-a-batch-entry-returns-the-original-message-and-adds-no-copy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-fiforetry-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var runId = Guid.NewGuid().ToString("N")[..8];
        var (retriedToken, freshToken) = ($"order-{runId}", $"invoice-{runId}");
        const string originalBody = "order placed", retryBody = "order placed (retry)", freshBody = "invoice issued";

        var first = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = originalBody, MessageGroupId = "ledger", MessageDeduplicationId = retriedToken,
        });
        Ensure(Uuid().IsMatch(first.MessageId), $"the original send's MessageId '{first.MessageId}' is not a UUID");
        Ensure(first.SequenceNumber is { Length: > 0 } && first.SequenceNumber.All(char.IsAsciiDigit),
            $"the original send's SequenceNumber '{first.SequenceNumber}' is not a digit string");
        var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "retry", MessageBody = retryBody, MessageGroupId = "ledger", MessageDeduplicationId = retriedToken },
                new() { Id = "fresh", MessageBody = freshBody, MessageGroupId = "ledger", MessageDeduplicationId = freshToken },
            ],
        });
        Ensure(output.Failed is null or { Count: 0 },
            $"the batch reported failed entries: [{string.Join(", ", (output.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var ok = (output.Successful ?? []).ToDictionary(e => e.Id);
        Ensure(ok.Keys.ToHashSet().SetEquals(["retry", "fresh"]),
            $"successful entry ids were [{string.Join(", ", ok.Keys.Order(StringComparer.Ordinal))}]");
        Ensure(ok["retry"].MessageId == first.MessageId, "the retried entry's MessageId differs from the original send's");
        Ensure(ok["retry"].SequenceNumber == first.SequenceNumber,
            $"the retried entry's SequenceNumber '{ok["retry"].SequenceNumber}' differs from the " +
            $"original '{first.SequenceNumber}'");
        Ensure(ok["fresh"].MessageId != first.MessageId,
            "the entry with a new deduplication id reused the original MessageId");
        Ensure(BigInteger.Parse(ok["fresh"].SequenceNumber) > BigInteger.Parse(first.SequenceNumber),
            $"the new entry's SequenceNumber '{ok["fresh"].SequenceNumber}' is not after the " +
            $"original '{first.SequenceNumber}'");

        List<string> bodies = [];
        List<string> ids = [];
        var deadline = FidelityTime.StartNew();
        while (bodies.Count < 2 && deadline.Elapsed.TotalSeconds < 60)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
            {
                bodies.Add(m.Body);
                ids.Add(m.MessageId);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        // A long poll after the two deliveries would surface a third, duplicate copy.
        var extra = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
        bodies.AddRange((extra.Messages ?? []).Select(m => m.Body));
        Ensure(bodies.SequenceEqual([originalBody, freshBody]),
            $"the group delivered [{string.Join(", ", bodies)}], expected exactly ['{originalBody}', '{freshBody}']");
        Ensure(ids[0] == first.MessageId, "the delivered first message is not the original send");
    }

    /// <summary>A cleanup running <paramref name="undo"/> where any failure but the resource's not-found code raises.</summary>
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
