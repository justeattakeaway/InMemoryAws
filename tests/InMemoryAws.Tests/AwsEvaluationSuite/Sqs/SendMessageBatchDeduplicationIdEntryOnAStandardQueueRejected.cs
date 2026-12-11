// Translated from behavioral/sqs/check_send_message_batch_deduplication_id_entry_on_a_standard_queue_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-deduplication-id-entry-on-a-standard-queue-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchDeduplicationIdEntryOnAStandardQueueRejected
{
    private const string Check = "send-message-batch-deduplication-id-entry-on-a-standard-queue-rejected";

    /// <summary>
    /// A SendMessageBatch entry carrying a MessageDeduplicationId on a standard queue is refused,
    /// the refused body is never delivered, and its sibling entry lands.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatchRequestEntry.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-deduplication-id-entry-on-a-standard-queue-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-stdbatchdedup-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var runId = Guid.NewGuid().ToString("N")[..8];
        var token = $"tok-{runId}";
        var (plain, tokened) = ($"plain-{runId}", $"tokened-{runId}");
        var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "plain", MessageBody = plain },
                new() { Id = "tokened", MessageBody = tokened, MessageDeduplicationId = token },
            ],
        });
        var failed = (output.Failed ?? []).ToDictionary(e => e.Id);
        Ensure(failed.Keys.ToHashSet().SetEquals(["tokened"]),
            $"failed entry ids were [{string.Join(", ", failed.Keys.Order(StringComparer.Ordinal))}]");
        var got = (failed["tokened"].Code, failed["tokened"].Message, failed["tokened"].SenderFault);
        Ensure(got == ("InvalidParameterValue", "The request include parameter that is not valid for this queue type", true),
            $"the refused entry reported {got}");
        var landed = (output.Successful ?? []).Select(e => e.Id).ToList();
        Ensure(landed.SequenceEqual(["plain"]), $"successful entry ids were [{string.Join(", ", landed)}]");

        // The legal neighbour: the same entry without the deduplication id is accepted.
        var again = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = [new() { Id = "tokened", MessageBody = $"{tokened}-plain" }],
        });
        Ensure(again.Failed is null or { Count: 0 },
            $"the entry without a token failed: [{string.Join(", ", (again.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");

        List<string> bodies = [];
        var deadline = FidelityTime.StartNew();
        while (bodies.Count < 2 && deadline.Elapsed.TotalSeconds < 60)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        // One more long poll: a refused body that was stored anyway would surface here.
        var extra = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
        bodies.AddRange((extra.Messages ?? []).Select(m => m.Body));
        var sortedBodies = bodies.Order(StringComparer.Ordinal).ToList();
        Ensure(sortedBodies.SequenceEqual(new[] { plain, $"{tokened}-plain" }.Order(StringComparer.Ordinal)),
            $"the queue delivered [{string.Join(", ", sortedBodies)}]; the refused entry's body must never appear");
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
