// Translated from behavioral/sqs/check_repeated_short_polls_receive_every_message_exactly_once_while_held.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.repeated-short-polls-receive-every-message-exactly-once-while-held</summary>
[Category("AwsEvaluationSuite")]
public sealed class RepeatedShortPollsReceiveEveryMessageExactlyOnceWhileHeld
{
    private const int Count = 15;
    private const int BudgetS = 60;

    /// <summary>
    /// On a standard queue holding fewer than 1,000 messages, repeated short polls return every
    /// sent message exactly once while the receives keep it hidden.
    /// </summary>
    [Test]
    [DisplayName("sqs.repeated-short-polls-receive-every-message-exactly-once-while-held")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-shortsweep-"),
            Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = "0", ["VisibilityTimeout"] = "300" },
            Tags = new() { ["sim2real"] = "short-poll-sweep" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var token = Guid.NewGuid().ToString("N")[..10];
        var sent = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var start = 0; start < Count; start += 10)
        {
            var entries = Enumerable.Range(start, Math.Min(start + 10, Count) - start)
                .Select(i => new SendMessageBatchRequestEntry { Id = $"m{i}", MessageBody = $"item-{i:00}-{token}" }).ToList();
            var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries });
            Ensure((resp.Failed ?? []).Count == 0, $"a valid batch entry failed: [{string.Join(", ", (resp.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
            foreach (var e in resp.Successful)
            {
                sent[e.MessageId] = $"item-{int.Parse(e.Id[1..], CultureInfo.InvariantCulture):00}-{token}";
            }
        }

        Ensure(sent.Count == Count, $"expected {Count} distinct MessageIds, got {sent.Count}");

        var received = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (received.Select(m => m.MessageId).Distinct().Count() < Count)
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(BudgetS))
            {
                var missing = sent.Values.Except(received.Select(m => m.Body)).Order(StringComparer.Ordinal);
                throw Fail(
                    $"short polls over {BudgetS}s returned {received.Count} message(s); " +
                    $"never saw [{string.Join(", ", missing)}]");
            }

            received.AddRange((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0,
            })).Messages ?? []);
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var ids = received.Select(m => m.MessageId).ToList();
        var repeats = ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Ensure(repeats.Count == 0,
            $"a message hidden by a 300 s visibility timeout came back {repeats.Count} time(s) early");
        Ensure(ids.ToHashSet().SetEquals(sent.Keys),
            $"short polls returned {ids.ToHashSet().Except(sent.Keys).Count()} message id(s) that were never sent");
        foreach (var m in received)
        {
            Ensure(m.Body == sent[m.MessageId],
                $"message body '{m.Body}' does not match what was sent, '{sent[m.MessageId]}'");
        }

        var more = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0,
        })).Messages ?? [];
        Ensure(more.Count == 0, $"every message is in flight, yet a short poll returned {more.Count}");

        for (var start = 0; start < received.Count; start += 10)
        {
            var chunk = received.Skip(start).Take(10).ToList();
            var resp = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. chunk.Select((m, n) => new DeleteMessageBatchRequestEntry { Id = $"d{n}", ReceiptHandle = m.ReceiptHandle })],
            });
            Ensure((resp.Failed ?? []).Count == 0, $"deleting a held message failed: [{string.Join(", ", (resp.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        }
    }
}
