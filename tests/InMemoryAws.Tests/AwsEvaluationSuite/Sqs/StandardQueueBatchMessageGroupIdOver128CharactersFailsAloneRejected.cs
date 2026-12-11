// Translated from behavioral/sqs/check_standard_queue_batch_message_group_id_over_128_characters_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-batch-message-group-id-over-128-characters-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueBatchMessageGroupIdOver128CharactersFailsAloneRejected
{
    private const string Check = "standard-queue-batch-message-group-id-over-128-characters-fails-alone-rejected";
    private static readonly string AtLimit = new('t', 128);
    private static readonly string OverLimit = new('t', 129);

    // The batch entry's message is the bare rule, without the value or a trailing period.
    private const string WantMessage =
        "MessageGroupId can only include alphanumeric and punctuation characters. 1 to 128 in length";

    /// <summary>
    /// On a standard queue, a SendMessageBatch entry whose MessageGroupId is 129 characters fails on
    /// its own while a 128-character sibling is enqueued and carries its group id to the consumer.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatchRequestEntry.html
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-batch-message-group-id-over-128-characters-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var nonce = Guid.NewGuid().ToString("N")[..10];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sqs-stdgroup-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(GoneOk(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var (atBody, overBody) = ($"group-at-limit-{nonce}", $"group-over-limit-{nonce}");
        var resp = await Batch(sqs, url,
        [
            new() { Id = "at", MessageBody = atBody, MessageGroupId = AtLimit },
            new() { Id = "over", MessageBody = overBody, MessageGroupId = OverLimit },
        ]);
        Ensure((resp.Successful ?? []).Select(e => e.Id).SequenceEqual(["at"]),
            "only the 128-character group id should be accepted; Successful was " +
            $"[{string.Join(", ", (resp.Successful ?? []).Select(e => e.Id))}]");
        (string, string, string, bool?)[] wantFailed = [("over", "InvalidParameterValue", WantMessage, true)];
        var failed = (resp.Failed ?? []).Select(f => (f.Id, f.Code, f.Message, f.SenderFault)).ToList();
        Ensure(failed.SequenceEqual(wantFailed),
            $"the 129-character group id should fail alone as a sender fault; Failed was [{string.Join(", ", failed)}]");

        // Independent read: only the at-limit entry reached the queue, with its group id intact.
        var found = await TakeAll(sqs, url, 1, budgetS: 60.0);
        Ensure(found.Count == 1 && found.GetValueOrDefault(atBody) == AtLimit,
            "the queue should hold only the at-limit message with its 128-character group id; got " +
            $"{{{string.Join(", ", found.Select(kv => $"'{kv.Key}': {kv.Value.Length}"))}}} (body -> group id length)");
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

    /// <summary>Body -> MessageGroupId of every message, received and deleted until two polls are empty.</summary>
    private static async Task<Dictionary<string, string>> TakeAll(AmazonSQSClient sqs, string url, int want, double budgetS)
    {
        var found = new Dictionary<string, string>();
        var quiet = 0;
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < budgetS && (found.Count < want || quiet < 2))
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
            quiet = got.Count > 0 ? 0 : quiet + 1;
            foreach (var m in got)
            {
                found[m.Body] = (m.Attributes ?? []).GetValueOrDefault("MessageGroupId", "");
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return found;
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
