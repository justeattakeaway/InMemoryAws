// Translated from behavioral/sqs/check_fifo_producer_retry_with_same_dedup_id_keeps_group_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Numerics;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-producer-retry-with-same-dedup-id-keeps-group-order</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class FifoProducerRetryWithSameDedupIdKeepsGroupOrder
{
    private const string Check = "fifo-producer-retry-with-same-dedup-id-keeps-group-order";
    private const string GroupId = "ledger-7";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A FIFO producer that re-sends an earlier message with its deduplication id, after later
    /// messages of the group were sent, gets the original id back and leaves the group's order intact.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-producer-retry-with-same-dedup-id-keeps-group-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-fiforetry-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        Task<SendMessageResponse> Send(string body, string dedup) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = body, MessageGroupId = GroupId, MessageDeduplicationId = dedup,
        });

        var first = await Send("entry-1", "dedup-entry-1");
        var second = await Send("entry-2", "dedup-entry-2");
        var retried = await Send("entry-1", "dedup-entry-1");
        var third = await Send("entry-3", "dedup-entry-3");

        foreach (var (label, sent) in new[] { ("first", first), ("second", second), ("third", third) })
        {
            Ensure(Uuid().IsMatch(sent.MessageId),
                $"the {label} send's MessageId must be a lowercase UUID, got '{sent.MessageId}'");
            Ensure(sent.SequenceNumber is { Length: > 0 } && sent.SequenceNumber.All(char.IsAsciiDigit),
                $"the {label} send's SequenceNumber must be a digit string, got '{sent.SequenceNumber}'");
        }

        var sentIds = new HashSet<string> { first.MessageId, second.MessageId, third.MessageId };
        Ensure(sentIds.Count == 3, "three distinct sends must answer with three distinct MessageIds");

        Ensure(retried.MessageId == first.MessageId,
            $"the retried send must answer with the original MessageId '{first.MessageId}', " +
            $"got '{retried.MessageId}'");
        Ensure(retried.SequenceNumber == first.SequenceNumber,
            "the retried send must answer with the original SequenceNumber " +
            $"'{first.SequenceNumber}', got '{retried.SequenceNumber}'");
        var sequence = new[] { first, second, third }.Select(r => BigInteger.Parse(r.SequenceNumber)).ToList();
        Ensure(sequence.SequenceEqual(sequence.Order()) && sequence.Distinct().Count() == 3,
            $"distinct sends of one group must take increasing sequence numbers, got [{string.Join(", ", sequence)}]");

        var started = FidelityTime.StartNew();
        List<Message> delivered = [];
        double? latency = null;
        while (delivered.Count < 3 && started.Elapsed.TotalSeconds < 60)
        {
            var batch = await Take(sqs, url);
            if (batch.Count > 0 && latency is null)
            {
                latency = started.Elapsed.TotalSeconds;
            }

            delivered.AddRange(batch);
        }

        var bodies = delivered.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["entry-1", "entry-2", "entry-3"]),
            $"the group must deliver each distinct message once, in send order; got [{string.Join(", ", bodies)}]");
        var ids = delivered.Select(m => m.MessageId).ToList();
        string[] expectedIds = [first.MessageId, second.MessageId, third.MessageId];
        Ensure(ids.SequenceEqual(expectedIds), $"delivered MessageIds [{string.Join(", ", ids)}], expected [{string.Join(", ", expectedIds)}]");
        var seqs = delivered.Select(m => (m.Attributes ?? []).GetValueOrDefault("SequenceNumber")).ToList();
        string[] expectedSeqs = [first.SequenceNumber, second.SequenceNumber, third.SequenceNumber];
        Ensure(seqs.SequenceEqual(expectedSeqs),
            "each delivered message must carry the SequenceNumber its send returned; " +
            $"got [{string.Join(", ", seqs)}], expected [{string.Join(", ", expectedSeqs)}]");

        // A duplicate created by the retry would surface after the three; hold the queue empty for a
        // window derived from how long the first delivery took.
        var window = Math.Max(10.0, 3 * (latency ?? 0.0));
        List<string> late = [];
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < window)
        {
            late.AddRange((await Take(sqs, url)).Select(m => m.Body));
        }

        Ensure(late.Count == 0, $"the retry must not enqueue a second copy; later receives gave [{string.Join(", ", late)}]");
    }

    /// <summary>One receive of up to ten messages, each deleted once read.</summary>
    private static async Task<List<Message>> Take(AmazonSQSClient sqs, string url)
    {
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
            MessageSystemAttributeNames = ["SequenceNumber"],
        })).Messages ?? [];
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
