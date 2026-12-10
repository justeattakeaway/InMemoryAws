// Translated from behavioral/sqs/check_repeated_short_polls_hand_out_every_message_exactly_once.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.repeated-short-polls-hand-out-every-message-exactly-once</summary>
[Category("AwsEvaluationSuite")]
public sealed class RepeatedShortPollsHandOutEveryMessageExactlyOnce
{
    private const string Check = "repeated-short-polls-hand-out-every-message-exactly-once";
    private const int Count = 15;

    /// <summary>
    /// Repeated short polls of a small standard queue hand out every message, none twice while it
    /// is in flight and never more than requested per call.
    /// </summary>
    [Test]
    [DisplayName("sqs.repeated-short-polls-hand-out-every-message-exactly-once")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-short-drain-"),
            Attributes = new() { ["VisibilityTimeout"] = "600", ["ReceiveMessageWaitTimeSeconds"] = "0" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var sent = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var start in new[] { 0, 10 })
        {
            var entries = Enumerable.Range(start, Math.Min(start + 10, Count) - start)
                .Select(i => new SendMessageBatchRequestEntry { Id = $"m{i}", MessageBody = $"parcel {i:00}" }).ToList();
            var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries });
            Ensure((resp.Failed ?? []).Count == 0, $"send batch failed [{string.Join(", ", (resp.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
            var bodies = entries.ToDictionary(e => e.Id, e => e.MessageBody);
            foreach (var ok in resp.Successful)
            {
                sent[ok.MessageId] = bodies[ok.Id];
            }
        }

        Ensure(sent.Count == Count, $"{sent.Count} distinct MessageIds for {Count} sends");

        var received = new Dictionary<string, string>(StringComparer.Ordinal);
        var handles = new List<string>();
        var repeats = new List<string>();
        var oversized = new List<int>();
        for (var i = 0; i < 40; i++)
        {
            if (received.Count == Count)
            {
                break;
            }

            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 4, WaitTimeSeconds = 0,
            })).Messages ?? [];
            if (batch.Count > 4)
            {
                oversized.Add(batch.Count);
            }

            foreach (var msg in batch)
            {
                if (received.ContainsKey(msg.MessageId))
                {
                    repeats.Add(msg.MessageId);
                }

                received[msg.MessageId] = msg.Body;
                handles.Add(msg.ReceiptHandle);
            }

            if (batch.Count == 0)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }

        Ensure(oversized.Count == 0, $"short polls asking for 4 returned batches of [{string.Join(", ", oversized)}]");
        Ensure(repeats.Count == 0, $"{repeats.Count} message(s) were handed out twice while in flight");
        Ensure(received.Count == sent.Count && received.All(kv => sent.TryGetValue(kv.Key, out var b) && b == kv.Value),
            $"repeated short polls handed out {received.Count} of {Count} messages; missing bodies " +
            $"[{string.Join(", ", sent.Values.Except(received.Values).Order(StringComparer.Ordinal))}], unexpected " +
            $"[{string.Join(", ", received.Values.Except(sent.Values).Order(StringComparer.Ordinal))}]");

        var extra = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
        Ensure(extra.Messages is null or { Count: 0 },
            "with every message in flight a long poll still returned " +
            $"[{string.Join(", ", (extra.Messages ?? []).Select(m => m.Body))}]");

        for (var start = 0; start < handles.Count; start += 10)
        {
            var chunk = handles.Skip(start).Take(10).ToList();
            var resp = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. chunk.Select((h, i) => new DeleteMessageBatchRequestEntry { Id = $"d{i}", ReceiptHandle = h })],
            });
            Ensure((resp.Failed ?? []).Count == 0, $"delete batch failed [{string.Join(", ", (resp.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        }
    }
}
