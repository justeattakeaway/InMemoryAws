// Translated from behavioral/sqs/check_short_poll_receives_keep_returning_until_every_message_is_drained.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.short-poll-receives-keep-returning-until-every-message-is-drained</summary>
[Category("AwsEvaluationSuite")]
public sealed class ShortPollReceivesKeepReturningUntilEveryMessageIsDrained
{
    private const string Check = "short-poll-receives-keep-returning-until-every-message-is-drained";
    private const int Sent = 12;
    private const int PerReceive = 4;
    private const int MaxReceives = 30;

    /// <summary>
    /// Short-poll receives return at most MaxNumberOfMessages each and only what was sent, and a
    /// consumer that keeps short-polling a queue of under 1,000 messages receives every one.
    /// </summary>
    [Test]
    [DisplayName("sqs.short-poll-receives-keep-returning-until-every-message-is-drained")]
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

        var runId = Guid.NewGuid().ToString("N")[..10];
        var bodies = Enumerable.Range(0, Sent).Select(i => $"{runId}-m{i:00}").ToList();
        for (var start = 0; start < Sent; start += 10)
        {
            var chunk = bodies.Skip(start).Take(10).ToList();
            var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. chunk.Select((b, j) => new SendMessageBatchRequestEntry { Id = $"e{start + j}", MessageBody = b })],
            });
            Ensure((resp.Failed ?? []).Count == 0, $"batch send refused entries: [{string.Join(", ", (resp.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
            Ensure(resp.Successful.Count == chunk.Count, $"batch send accepted {resp.Successful.Count} of {chunk.Count} entries");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < MaxReceives; i++)
        {
            if (seen.SetEquals(bodies))
            {
                break;
            }

            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = PerReceive, WaitTimeSeconds = 0,
            })).Messages ?? [];
            Ensure(msgs.Count <= PerReceive, $"a receive capped at {PerReceive} returned {msgs.Count} messages");
            var foreign = msgs.Select(m => m.Body).Where(b => !bodies.Contains(b)).ToList();
            Ensure(foreign.Count == 0, $"a receive returned bodies that were never sent: [{string.Join(", ", foreign)}]");
            if (msgs.Count > 0)
            {
                var output = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
                {
                    QueueUrl = url,
                    Entries = [.. msgs.Select((m, n) => new DeleteMessageBatchRequestEntry { Id = $"d{n}", ReceiptHandle = m.ReceiptHandle })],
                });
                Ensure((output.Failed ?? []).Count == 0, $"deleting received messages failed: [{string.Join(", ", (output.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
                seen.UnionWith(msgs.Select(m => m.Body));
            }
        }

        var missing = bodies.Except(seen).Order(StringComparer.Ordinal).ToList();
        Ensure(missing.Count == 0,
            $"{missing.Count} of {Sent} messages never came back over {MaxReceives} short polls: " +
            $"[{string.Join(", ", missing)}]");

        // The queue counters converge on empty once every message is deleted.
        var deadline = FidelityTime.StartNew();
        (int, int) depth;
        while (true)
        {
            depth = await Depth(sqs, url);
            if (depth == (0, 0) || deadline.Elapsed >= TimeSpan.FromSeconds(90))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(depth == (0, 0), $"after deleting all {Sent} messages the queue reports (visible, in flight) = {depth}");
    }

    private static async Task<(int, int)> Depth(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture));
    }
}
