// Translated from behavioral/sqs/check_fifo_batch_over_ten_entries_rejected_claims_no_deduplication_ids.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-batch-over-ten-entries-rejected-claims-no-deduplication-ids</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoBatchOverTenEntriesRejectedClaimsNoDeduplicationIds
{
    private const string GroupId = "ordered-group";
    private const string NotFound = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// On a FIFO queue an 11-entry SendMessageBatch is refused whole and claims none of its
    /// deduplication ids: 10 entries reusing the first ten are then all delivered, in batch order,
    /// and a message reusing the eleventh entry's id is delivered after them.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-batch-over-ten-entries-rejected-claims-no-deduplication-ids")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName() + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Attributes = new() { ["FifoQueue"] = "true" } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), NotFound));

        var (code, message) = await SqsFidelity.Refusal(
            () => sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = Entries("refused", 11) }),
            "an 11-entry SendMessageBatch was accepted");
        Ensure((code, message) == ("AWS.SimpleQueueService.TooManyEntriesInBatchRequest", "Maximum number of entries per request are 10. You have sent 11."),
            $"the 11-entry FIFO batch was refused with {(code, message)}");

        var depth = await SqsFidelity.Counts(sqs, url);
        Ensure(depth == ("0", "0"), $"the refused batch left messages on the queue: {depth}");

        // The legal neighbour: 10 entries reusing the refused batch's first ten dedup ids. Had the
        // refused batch claimed them, these would be accepted but never delivered.
        var accepted = Entries("accepted", 10);
        var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = accepted });
        Ensure((resp.Failed ?? []).Count == 0, $"the 10-entry FIFO batch reported failures [{string.Join(", ", (resp.Failed ?? []).Select(f => f.Id))}]");
        var okIds = (resp.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(okIds.SequenceEqual(accepted.Select(e => e.Id).Order(StringComparer.Ordinal)), $"the 10-entry FIFO batch acknowledged Ids {SqsFidelity.Repr(okIds)}");

        var bodies = await ReceiveInOrder(sqs, url, want: 10, budgetS: 40);
        var expected = accepted.Select(e => e.MessageBody).ToList();
        Ensure(bodies.SequenceEqual(expected), $"expected the ten accepted bodies in batch order {SqsFidelity.Repr(expected)}, received {SqsFidelity.Repr(bodies)}");

        // The over-limit entry's own id: had the refused batch claimed it, this send would be
        // acknowledged but its message never delivered.
        var last = Entries("refused", 11)[10];
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "eleventh id body", MessageGroupId = GroupId, MessageDeduplicationId = last.MessageDeduplicationId,
        });
        var tail = await ReceiveInOrder(sqs, url, want: 1, budgetS: 20);
        Ensure(tail.SequenceEqual(["eleventh id body"]), $"a message reusing the eleventh entry's deduplication id was not delivered: {SqsFidelity.Repr(tail)}");
    }

    /// <summary><paramref name="count"/> entries of one message group whose dedup ids repeat across prefixes.</summary>
    private static List<SendMessageBatchRequestEntry> Entries(string prefix, int count) =>
        Enumerable.Range(0, count).Select(n => new SendMessageBatchRequestEntry
        {
            Id = $"{prefix}-{n}", MessageBody = $"{prefix} body {n}", MessageGroupId = GroupId, MessageDeduplicationId = $"token-{n:00}",
        }).ToList();

    /// <summary>Bodies in the order the group hands them out, deleting each, until <paramref name="want"/> or the budget.</summary>
    private static async Task<List<string>> ReceiveInOrder(AmazonSQSClient sqs, string url, int want, double budgetS)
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
}
