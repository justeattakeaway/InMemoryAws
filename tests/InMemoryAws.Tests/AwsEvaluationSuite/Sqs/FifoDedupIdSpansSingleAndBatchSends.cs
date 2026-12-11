// Translated from behavioral/sqs/check_fifo_dedup_id_spans_single_and_batch_sends.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-dedup-id-spans-single-and-batch-sends</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class FifoDedupIdSpansSingleAndBatchSends
{
    private const string Check = "fifo-dedup-id-spans-single-and-batch-sends";
    private const string GroupId = "orders-eu";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A FIFO deduplication id is one space across SendMessage and SendMessageBatch: a batch entry
    /// reusing a single send's id, and a single send reusing a batch entry's id, return the first id.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-dedup-id-spans-single-and-batch-sends")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-fifospan-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var single = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "placed-by-single", MessageGroupId = GroupId, MessageDeduplicationId = "token-alpha",
        });
        AssertIdsShaped("the single send's", single.MessageId, single.SequenceNumber);

        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "reuse", MessageBody = "batch-copy-of-alpha", MessageGroupId = GroupId, MessageDeduplicationId = "token-alpha" },
                new() { Id = "fresh", MessageBody = "placed-by-batch", MessageGroupId = GroupId, MessageDeduplicationId = "token-beta" },
            ],
        });
        var failed = batch.Failed ?? [];
        Ensure(failed.Count == 0,
            $"no entry of the batch may fail; Failed was [{string.Join(", ", failed.Select(f => (f.Id, f.Code, f.Message)))}]");
        var byId = (batch.Successful ?? []).ToDictionary(e => e.Id);
        Ensure(byId.Keys.Order(StringComparer.Ordinal).SequenceEqual(["fresh", "reuse"]),
            $"both entries must be reported Successful; got ids [{string.Join(", ", byId.Keys.Order(StringComparer.Ordinal))}]");
        foreach (var (entryId, entry) in byId.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            AssertIdsShaped($"batch entry '{entryId}'", entry.MessageId, entry.SequenceNumber);
        }

        Ensure(byId["fresh"].SequenceNumber != single.SequenceNumber,
            "the entry with a new deduplication id must take a new SequenceNumber");
        Ensure(byId["reuse"].MessageId == single.MessageId,
            "the entry reusing the single send's deduplication id must answer with its MessageId " +
            $"'{single.MessageId}', got '{byId["reuse"].MessageId}'");
        Ensure(byId["reuse"].SequenceNumber == single.SequenceNumber,
            "the reusing entry must answer with the single send's SequenceNumber " +
            $"'{single.SequenceNumber}', got '{byId["reuse"].SequenceNumber}'");
        Ensure(byId["fresh"].MessageId != single.MessageId,
            "the entry with a new deduplication id must be a new message, but it reused the first id");

        var again = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "single-copy-of-beta", MessageGroupId = GroupId, MessageDeduplicationId = "token-beta",
        });
        Ensure(again.MessageId == byId["fresh"].MessageId,
            "a single send reusing the batch entry's deduplication id must answer with its MessageId " +
            $"'{byId["fresh"].MessageId}', got '{again.MessageId}'");

        var started = FidelityTime.StartNew();
        double? latency = null;
        List<string> delivered = [];
        while (delivered.Count < 2 && started.Elapsed.TotalSeconds < 60)
        {
            var got = await Take(sqs, url);
            if (got.Count > 0 && latency is null)
            {
                latency = started.Elapsed.TotalSeconds;
            }

            delivered.AddRange(got.Select(m => m.Body));
        }

        Ensure(delivered.SequenceEqual(["placed-by-single", "placed-by-batch"]),
            "the group must deliver only the first copy of each deduplication id, in order; " +
            $"got [{string.Join(", ", delivered)}]");

        var window = Math.Max(10.0, 3 * (latency ?? 0.0));
        List<string> late = [];
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < window)
        {
            late.AddRange((await Take(sqs, url)).Select(m => m.Body));
        }

        Ensure(late.Count == 0, $"a deduplicated copy was delivered later: [{string.Join(", ", late)}]");
    }

    /// <summary>A FIFO send answers with a UUID MessageId and a digit-string SequenceNumber.</summary>
    private static void AssertIdsShaped(string label, string messageId, string sequenceNumber)
    {
        Ensure(Uuid().IsMatch(messageId), $"{label} MessageId must be a lowercase UUID, got '{messageId}'");
        Ensure(sequenceNumber is { Length: > 0 } && sequenceNumber.All(char.IsAsciiDigit),
            $"{label} SequenceNumber must be a digit string, got '{sequenceNumber}'");
    }

    /// <summary>One receive of up to ten messages, each deleted once read.</summary>
    private static async Task<List<Message>> Take(AmazonSQSClient sqs, string url)
    {
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        foreach (var m in got)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return got;
    }

    /// <summary>A cleanup running <paramref name="undo"/> that returns only on the resource's own not-found codes.</summary>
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
