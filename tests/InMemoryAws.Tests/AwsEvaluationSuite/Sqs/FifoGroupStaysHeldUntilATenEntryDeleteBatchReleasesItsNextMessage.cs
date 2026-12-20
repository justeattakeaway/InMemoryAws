// Translated from behavioral/sqs/check_fifo_group_stays_held_until_a_ten_entry_delete_batch_releases_its_next_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-group-stays-held-until-a-ten-entry-delete-batch-releases-its-next-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoGroupStaysHeldUntilATenEntryDeleteBatchReleasesItsNextMessage
{
    private const string Check = "fifo-group-stays-held-until-a-ten-entry-delete-batch-releases-its-next-message";
    private const string TooMany = "AWS.SimpleQueueService.TooManyEntriesInBatchRequest";
    private const string TooManyMsg = "Maximum number of entries per request are 10. You have sent 11.";

    /// <summary>
    /// A FIFO group whose head is in flight hands out nothing behind it; an 11-entry
    /// DeleteMessageBatch is refused and keeps the head held, and a 10-entry one releases the next.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_DeleteMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-group-stays-held-until-a-ten-entry-delete-batch-releases-its-next-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-fifodel10-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true", ["VisibilityTimeout"] = "300" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        // Ten groups of one message each, then a second message behind the head of group g0.
        var heads = Enumerable.Range(0, 10).Select(i => $"head-of-g{i}").ToList();
        var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = heads.Select((b, i) => new SendMessageBatchRequestEntry { Id = $"s{i}", MessageBody = b, MessageGroupId = $"g{i}" }).ToList(),
        });
        Ensure((sent.Successful ?? []).Count == 10 && (sent.Failed ?? []).Count == 0,
            $"the 10-entry send answered Failed [{string.Join(", ", (sent.Failed ?? []).Select(f => f.Id))}]");
        const string tail = "second-of-g0";
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = tail, MessageGroupId = "g0" });

        // One message per receive: each group's head is the only message of it not held back.
        List<Message> first = [];
        foreach (var _ in heads)
        {
            first.AddRange((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20 })).Messages ?? []);
        }

        var firstBodies = first.Select(m => m.Body).Order(StringComparer.Ordinal).ToList();
        Ensure(firstBodies.SequenceEqual(heads.Order(StringComparer.Ordinal)),
            $"ten one-message receives returned {SqsFidelity.Repr(firstBodies)}, expected the ten group heads");
        var handles = first.Select((m, i) => new DeleteMessageBatchRequestEntry { Id = $"d{i}", ReceiptHandle = m.ReceiptHandle }).ToList();
        var extra = new DeleteMessageBatchRequestEntry { Id = "d10", ReceiptHandle = first[0].ReceiptHandle };
        var got = await SqsFidelity.Refusal(() => sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest { QueueUrl = url, Entries = [.. handles, extra] }),
            "expected the batch to be refused, but it succeeded");
        Ensure(got == (TooMany, TooManyMsg), $"the 11-entry DeleteMessageBatch answered {got}");

        // The heads stay in flight for 300 s, so g0 stays held unless the refused batch deleted them.
        var held = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(held.Count == 0, $"after the refused batch the held groups handed out {SqsFidelity.Repr(held.Select(m => m.Body))}");

        var done = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest { QueueUrl = url, Entries = handles });
        Ensure((done.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).SequenceEqual(handles.Select(h => h.Id).Order(StringComparer.Ordinal)),
            $"the 10-entry DeleteMessageBatch answered Successful [{string.Join(", ", (done.Successful ?? []).Select(e => e.Id))}], Failed [{string.Join(", ", (done.Failed ?? []).Select(e => e.Id))}]");
        Ensure((done.Failed ?? []).Count == 0, $"the 10-entry DeleteMessageBatch had Failed [{string.Join(", ", (done.Failed ?? []).Select(e => e.Id))}]");

        var nxt = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 20 })).Messages ?? [];
        Ensure(nxt.Select(m => m.Body).SequenceEqual([tail]),
            $"after the heads were deleted the queue handed out {SqsFidelity.Repr(nxt.Select(m => m.Body))}, expected only '{tail}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = nxt[0].ReceiptHandle });
    }
}
