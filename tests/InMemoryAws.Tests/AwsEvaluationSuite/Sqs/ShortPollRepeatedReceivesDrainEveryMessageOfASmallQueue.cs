// Translated from behavioral/sqs/check_short_poll_repeated_receives_drain_every_message_of_a_small_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.short-poll-repeated-receives-drain-every-message-of-a-small-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class ShortPollRepeatedReceivesDrainEveryMessageOfASmallQueue
{
    private const string Check = "short-poll-repeated-receives-drain-every-message-of-a-small-queue";
    private const int Count = 15;
    private const int HideS = 600;

    /// <summary>
    /// On a queue of fewer than 1,000 messages, repeated short-poll receives return every message
    /// sent, each response holding at most MaxNumberOfMessages, and leave all of them in flight.
    /// </summary>
    [Test]
    [DisplayName("sqs.short-poll-repeated-receives-drain-every-message-of-a-small-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-shortdrain-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var runId = Guid.NewGuid().ToString("N")[..10];
        var sent = Enumerable.Range(0, Count).Select(i => $"drain-{runId}-{i:00}").ToHashSet(StringComparer.Ordinal);
        var ordered = sent.Order(StringComparer.Ordinal).ToList();
        foreach (var chunk in new[] { ordered[..10], ordered[10..] })
        {
            var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. chunk.Select((b, i) => new SendMessageBatchRequestEntry { Id = $"m{i}", MessageBody = b })],
            });
            Ensure((output.Failed ?? []).Count == 0, $"a send entry failed: [{string.Join(", ", (output.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        }

        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var handles = new Dictionary<string, string>(StringComparer.Ordinal);
        var calls = 0;
        for (calls = 1; calls < 41; calls++)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0, VisibilityTimeout = HideS,
            })).Messages ?? [];
            Ensure(msgs.Count <= 10, $"a short poll asked for 10 returned {msgs.Count} messages");
            foreach (var m in msgs)
            {
                seen[m.MessageId] = m.Body;
                handles[m.MessageId] = m.ReceiptHandle;
            }

            if (seen.Values.ToHashSet().SetEquals(sent))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(0.5));
        }

        calls = Math.Min(calls, 40);
        var got = seen.Values.ToHashSet(StringComparer.Ordinal);
        Ensure(got.SetEquals(sent),
            $"{calls} short polls returned {got.Count} of {Count} bodies; " +
            $"missing [{string.Join(", ", sent.Except(got).Order(StringComparer.Ordinal))}], unexpected [{string.Join(", ", got.Except(sent).Order(StringComparer.Ordinal))}]");

        var deadline = FidelityTime.StartNew();
        (int, int) counts;
        while (true)
        {
            counts = await Counts(sqs, url);
            if (counts == (0, Count) || deadline.Elapsed > TimeSpan.FromSeconds(90))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(counts == (0, Count), $"after the drain (visible, in flight) settled at {counts}, expected (0, {Count})");

        var leftover = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0 });
        Ensure(leftover.Messages is null or { Count: 0 },
            "a short poll with every message in flight returned " +
            $"[{string.Join(", ", (leftover.Messages ?? []).Select(m => m.Body))}]");

        var ids = handles.Keys.ToList();
        for (var start = 0; start < ids.Count; start += 10)
        {
            var output = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. ids.Skip(start).Take(10).Select((mid, i) => new DeleteMessageBatchRequestEntry { Id = $"d{i}", ReceiptHandle = handles[mid] })],
            });
            Ensure((output.Failed ?? []).Count == 0, $"a delete entry failed: [{string.Join(", ", (output.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        }
    }

    private static async Task<(int, int)> Counts(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture));
    }
}
