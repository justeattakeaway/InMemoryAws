// Translated from behavioral/sqs/check_short_polls_drain_every_message_of_a_small_standard_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.short-polls-drain-every-message-of-a-small-standard-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class ShortPollsDrainEveryMessageOfASmallStandardQueue
{
    private const string Check = "short-polls-drain-every-message-of-a-small-standard-queue";
    private const int Count = 15;

    /// <summary>
    /// Successive short polls of a standard queue holding fewer than 1,000 messages hand back
    /// every message sent, each under the MessageId its send returned, until none is left visible.
    /// </summary>
    [Test]
    [DisplayName("sqs.short-polls-drain-every-message-of-a-small-standard-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sdrain-"),
            // A long visibility timeout keeps every received message hidden for the whole drain.
            Attributes = new() { ["VisibilityTimeout"] = "600", ["ReceiveMessageWaitTimeSeconds"] = "0" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var runId = Guid.NewGuid().ToString("N")[..10];
        var sent = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var start = 0; start < Count; start += 10)
        {
            var entries = Enumerable.Range(start, Math.Min(start + 10, Count) - start)
                .Select(i => new SendMessageBatchRequestEntry { Id = $"m{i}", MessageBody = $"drain-{runId}-{i:00}" }).ToList();
            var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries });
            Ensure((resp.Failed ?? []).Count == 0, $"SendMessageBatch refused entries: [{string.Join(", ", (resp.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
            var byId = entries.ToDictionary(e => e.Id, e => e.MessageBody);
            foreach (var ok in resp.Successful)
            {
                sent[byId[ok.Id]] = ok.MessageId;
            }
        }

        Ensure(sent.Count == Count, $"{sent.Count} sends succeeded, expected {Count}");

        var received = new Dictionary<string, string>(StringComparer.Ordinal);
        var deadline = FidelityTime.StartNew();
        var limit = Remaining(ctx, 60);
        while (received.Count < Count && deadline.Elapsed < limit)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0,
            })).Messages ?? [];
            foreach (var m in msgs)
            {
                received[m.Body] = m.MessageId;
            }

            if (msgs.Count == 0)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }

        var missing = sent.Keys.Except(received.Keys).Order(StringComparer.Ordinal).ToList();
        Ensure(missing.Count == 0,
            $"repeated short polls returned {received.Count} of {Count} messages; never returned " +
            $"[{string.Join(", ", missing)}]");
        Ensure(received.Keys.ToHashSet().SetEquals(sent.Keys),
            $"short polls returned bodies that were never sent: [{string.Join(", ", received.Keys.Except(sent.Keys).Order(StringComparer.Ordinal))}]");
        var wrongIds = sent.Keys.Where(b => received[b] != sent[b]).Order(StringComparer.Ordinal).ToList();
        Ensure(wrongIds.Count == 0,
            $"{wrongIds.Count} message(s) came back under a MessageId other than the one their send " +
            $"returned: [{string.Join(", ", wrongIds)}]");

        // Every message is now in flight: the queue's own counters say none is left to receive.
        var want = new Dictionary<string, string>
        {
            ["ApproximateNumberOfMessages"] = "0",
            ["ApproximateNumberOfMessagesNotVisible"] = Count.ToString(CultureInfo.InvariantCulture),
        };
        var names = want.Keys.Order(StringComparer.Ordinal).ToList();
        var counts = new Dictionary<string, string>();
        deadline = FidelityTime.StartNew();
        limit = Remaining(ctx, 60);
        while (deadline.Elapsed < limit)
        {
            counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
            if (Same(counts, want))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(Same(counts, want), $"queue counters after the drain were {Show(counts)}, expected {Show(want)}");
    }

    /// <summary>Seconds a wait may take: ``cap_s``, or less when the runner has less time left.</summary>
    private static TimeSpan Remaining(FidelityContext ctx, double capS) =>
        TimeSpan.FromSeconds(Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0)));

    private static bool Same(Dictionary<string, string> got, Dictionary<string, string> want) =>
        got.Count == want.Count && want.All(kv => got.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private static string Show(Dictionary<string, string> attrs) =>
        "{" + string.Join(", ", attrs.Select(kv => $"'{kv.Key}': '{kv.Value}'")) + "}";
}
