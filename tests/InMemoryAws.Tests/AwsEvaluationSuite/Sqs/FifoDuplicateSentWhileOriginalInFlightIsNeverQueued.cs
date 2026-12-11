// Translated from behavioral/sqs/check_fifo_duplicate_sent_while_original_in_flight_is_never_queued.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-duplicate-sent-while-original-in-flight-is-never-queued</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class FifoDuplicateSentWhileOriginalInFlightIsNeverQueued
{
    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A FIFO send repeating the deduplication id of a message that is received but not deleted
    /// is accepted yet never queued: the original alone is redelivered, and once it is deleted the
    /// group yields nothing while a fresh id in the same group is still delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-duplicate-sent-while-original-in-flight-is-never-queued")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-dupinflight-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "30" },
            Tags = new() { ["sim2real"] = "dup-in-flight" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var token = Guid.NewGuid().ToString("N")[..10];
        var dedup = $"order-{token}";
        var original = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = $"original-{token}", MessageGroupId = "orders", MessageDeduplicationId = dedup,
        });
        Ensure(Uuid().IsMatch(original.MessageId), $"MessageId is not UUID-shaped: '{original.MessageId}'");
        Ensure(original.SequenceNumber is { Length: > 0 } && original.SequenceNumber.All(char.IsAsciiDigit),
            $"SequenceNumber is not a digit string: '{original.SequenceNumber}'");

        var (_, first) = await Latency(() => Receive(sqs, url), budgetS: 30);
        Ensure(first.Select(m => m.Body).SequenceEqual([$"original-{token}"]),
            $"first receive must return the original alone, got [{string.Join(", ", first.Select(m => m.Body))}]");

        // The original is in flight now; the repeat send lands while it is held.
        var repeat = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = $"repeat-{token}", MessageGroupId = "orders", MessageDeduplicationId = dedup,
        });
        Ensure(repeat.MessageId == original.MessageId,
            "a send repeating an in-flight message's deduplication id must be answered with the " +
            "original's MessageId");
        Ensure(repeat.SequenceNumber == original.SequenceNumber,
            $"the duplicate's SequenceNumber '{repeat.SequenceNumber}' must equal the original's '{original.SequenceNumber}'");

        // Release the original at once so it is redelivered; only it may come back.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = first[0].ReceiptHandle, VisibilityTimeout = 0,
        });
        var (latency, again) = await Latency(() => Receive(sqs, url), budgetS: 30);
        Ensure(again.Select(m => m.Body).SequenceEqual([$"original-{token}"]),
            $"after release the group must redeliver the original alone, got [{string.Join(", ", again.Select(m => m.Body))}]");
        var count = again[0].Attributes["ApproximateReceiveCount"];
        Ensure(count == "2", $"the redelivery must be the original's second receive, count '{count}'");
        var gotId = again[0].Attributes["MessageDeduplicationId"];
        Ensure(gotId == dedup, $"redelivered message carries deduplication id '{gotId}', sent '{dedup}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = again[0].ReceiptHandle });

        var seen = await AbsentFor(() => Receive(sqs, url), latency);
        Ensure(seen.Count == 0,
            "the duplicate must never be queued behind the original, but the group delivered " +
            $"[{string.Join(", ", seen.Select(m => m.Body))}]");
        // The counts also cover a duplicate held back as delayed or invisible, which no receive returns.
        await Converges(() => QueueCounts(sqs, url), ("0", "0", "0"), budgetS: 45,
            what: "visible, in-flight and delayed counts after the original was deleted");

        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = $"fresh-{token}", MessageGroupId = "orders", MessageDeduplicationId = $"order-next-{token}",
        });
        var (_, fresh) = await Latency(() => Receive(sqs, url), budgetS: 30);
        Ensure(fresh.Select(m => m.Body).SequenceEqual([$"fresh-{token}"]),
            $"a fresh deduplication id in the same group must be delivered, got [{string.Join(", ", fresh.Select(m => m.Body))}]");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = fresh[0].ReceiptHandle });
    }

    private static async Task<List<Message>> Receive(AmazonSQSClient sqs, string url) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1,
            MessageSystemAttributeNames = ["ApproximateReceiveCount", "MessageDeduplicationId"],
        })).Messages ?? [];

    /// <summary>(seconds, result) until <paramref name="observe"/> first returns something non-empty.</summary>
    private static async Task<(double Seconds, List<Message> Result)> Latency(Func<Task<List<Message>>> observe, double budgetS)
    {
        var start = FidelityTime.StartNew();
        while (true)
        {
            var result = await observe();
            if (result.Count > 0)
            {
                return (start.Elapsed.TotalSeconds, result);
            }

            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"nothing was received in {budgetS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>The queue's visible, in-flight and delayed message counts.</summary>
    private static async Task<(string, string, string)> QueueCounts(AmazonSQSClient sqs, string url)
    {
        var a = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames =
            [
                "ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible",
                "ApproximateNumberOfMessagesDelayed",
            ],
        })).Attributes;
        return (a["ApproximateNumberOfMessages"], a["ApproximateNumberOfMessagesNotVisible"],
            a["ApproximateNumberOfMessagesDelayed"]);
    }

    /// <summary>Poll <paramref name="read"/> until it equals <paramref name="want"/>; fail naming the last value otherwise.</summary>
    private static async Task<T> Converges<T>(Func<Task<T>> read, T want, double budgetS, string what)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = await read();
            if (EqualityComparer<T>.Default.Equals(got, want))
            {
                return got;
            }

            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"{what}: expected {want} within {budgetS}s, last read {got}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Everything <paramref name="observe"/> returned over max(floorS, factor * latencyS) seconds.</summary>
    private static async Task<List<Message>> AbsentFor(Func<Task<List<Message>>> observe, double latencyS, double factor = 3.0, double floorS = 10.0)
    {
        var deadline = FidelityTime.StartNew();
        var window = Math.Max(floorS, factor * latencyS);
        List<Message> seen = [];
        while (true)
        {
            seen.AddRange(await observe());
            if (deadline.Elapsed.TotalSeconds >= window)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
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
