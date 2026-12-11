// Translated from behavioral/sqs/check_short_poll_repeated_receives_return_every_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.short-poll-repeated-receives-return-every-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class ShortPollRepeatedReceivesReturnEveryMessage
{
    private const string Check = "short-poll-repeated-receives-return-every-message";
    private const int Count = 20;

    /// <summary>
    /// A short-poll receive may answer from a sample of servers, yet repeated short polls reach
    /// every message: the bodies drained this way are exactly the ones sent, and nothing remains.
    /// </summary>
    [Test]
    [DisplayName("sqs.short-poll-repeated-receives-return-every-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-shortpoll-"),
            Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = "0", ["VisibilityTimeout"] = "120" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var token = Guid.NewGuid().ToString("N")[..10];
        var sent = Enumerable.Range(0, Count).Select(i => $"{token}-{i:00}").ToHashSet(StringComparer.Ordinal);
        var ordered = sent.Order(StringComparer.Ordinal).ToList();
        for (var start = 0; start < Count; start += 10)
        {
            var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. ordered.Skip(start).Take(10).Select((b, i) => new SendMessageBatchRequestEntry { Id = $"{i}", MessageBody = b })],
            });
            Ensure((output.Failed ?? []).Count == 0 && output.Successful.Count == 10,
                $"send_message_batch at {start} answered Failed=[{string.Join(", ", (output.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}], " +
                $"{(output.Successful ?? []).Count} successful");
        }

        var received = new HashSet<string>(StringComparer.Ordinal);
        var polls = 0;
        while (!received.SetEquals(sent))
        {
            polls++;
            Ensure(polls <= 60,
                $"{polls - 1} short polls drained {received.Count} of {Count} messages; " +
                $"never returned: [{string.Join(", ", sent.Except(received).Order(StringComparer.Ordinal))}]");
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0,
            })).Messages ?? [];
            Ensure(batch.Count <= 10, $"a receive capped at 10 returned {batch.Count} messages");
            var stray = batch.Select(m => m.Body).Where(b => !sent.Contains(b)).Order(StringComparer.Ordinal).ToList();
            Ensure(stray.Count == 0, $"a short poll returned bodies that were never sent: [{string.Join(", ", stray)}]");
            if (batch.Count == 0)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(0.5));
                continue;
            }

            received.UnionWith(batch.Select(m => m.Body));
            var deleted = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. batch.Select((m, i) => new DeleteMessageBatchRequestEntry { Id = $"{i}", ReceiptHandle = m.ReceiptHandle })],
            });
            Ensure((deleted.Failed ?? []).Count == 0, $"deleting a short-poll batch failed: [{string.Join(", ", (deleted.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        }

        Ensure(received.SetEquals(sent),
            $"drained [{string.Join(", ", received.Order(StringComparer.Ordinal))}], expected [{string.Join(", ", ordered)}]");

        // A long poll queries every server, so an empty answer here means nothing was left behind.
        var rest = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        Ensure(rest.Messages is null or { Count: 0 },
            $"a long poll after the drain returned [{string.Join(", ", (rest.Messages ?? []).Select(m => m.Body))}]");
    }
}
