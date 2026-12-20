// Translated from behavioral/sqs/check_content_based_fifo_empty_dedup_id_rejected_without_falling_back_to_the_hash.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.content-based-fifo-empty-dedup-id-rejected-without-falling-back-to-the-hash</summary>
[Category("AwsEvaluationSuite")]
public sealed class ContentBasedFifoEmptyDedupIdRejectedWithoutFallingBackToTheHash
{
    private const string Check = "content-based-fifo-empty-dedup-id-rejected-without-falling-back-to-the-hash";
    private const string Rule = "MessageDeduplicationId can only include alphanumeric and punctuation characters. 1 to 128 in length";

    /// <summary>
    /// An empty MessageDeduplicationId on a content-based FIFO queue is refused, single and batched,
    /// rather than read as absent; the same body sent with no id, or a one-character id, is enqueued.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.content-based-fifo-empty-dedup-id-rejected-without-falling-back-to-the-hash")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var runId = Guid.NewGuid().ToString("N")[..10];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-cbd-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));

        var hashed = $"hashed body {runId}";
        var single = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = hashed, MessageGroupId = "g", MessageDeduplicationId = "",
        }), "the send was expected to be refused, but it succeeded");
        Ensure(single == ("InvalidParameterValue", $"Value  for parameter MessageDeduplicationId is invalid. Reason: {Rule}."),
            $"SendMessage with an empty MessageDeduplicationId gave {single}");

        var batched = await SqsFidelity.Refusal(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "valid", MessageBody = $"batch neighbour {runId}", MessageGroupId = "g" },
                new() { Id = "empty", MessageBody = $"batch empty id {runId}", MessageGroupId = "g", MessageDeduplicationId = "" },
            ],
        }), "the send was expected to be refused, but it succeeded");
        Ensure(batched == ("InvalidParameterValue", Rule), $"SendMessageBatch with one empty MessageDeduplicationId entry gave {batched}");

        // The refused sends consumed nothing: the body's hash and the batch neighbour are both unused.
        var fallback = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = hashed, MessageGroupId = "g" });
        Ensure(!string.IsNullOrEmpty(fallback.MessageId), $"an id-less send of the refused body was not accepted: {fallback}");
        var shortBody = $"one character id {runId}";
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = shortBody, MessageGroupId = "g", MessageDeduplicationId = "x" });
        var neighbour = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = [new() { Id = "valid", MessageBody = $"batch neighbour {runId}", MessageGroupId = "g" }],
        });
        Ensure((neighbour.Successful ?? []).Select(e => e.Id).SequenceEqual(["valid"]) && (neighbour.Failed ?? []).Count == 0,
            $"the batch neighbour alone was not accepted: {neighbour}");

        var bodies = await Bodies(sqs, url, 3);
        string[] expected = [hashed, shortBody, $"batch neighbour {runId}"];
        Ensure(bodies.SequenceEqual(expected),
            $"only the three accepted sends may be on the queue, in send order: got {SqsFidelity.Repr(bodies)}, expected {SqsFidelity.Repr(expected)}");
    }

    /// <summary>Every body on the queue, deleted as read, once <paramref name="want"/> arrived and two polls came back empty.</summary>
    private static async Task<List<string>> Bodies(AmazonSQSClient sqs, string url, int want)
    {
        List<string> seen = [];
        var quiet = 0;
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(60) && quiet < 2)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            foreach (var m in got)
            {
                seen.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }

            quiet = got.Count == 0 && seen.Count >= want ? quiet + 1 : 0;
        }

        return seen;
    }
}
