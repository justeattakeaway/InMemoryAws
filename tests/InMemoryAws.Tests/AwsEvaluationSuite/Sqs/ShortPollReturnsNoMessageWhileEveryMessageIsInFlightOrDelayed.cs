// Translated from behavioral/sqs/check_short_poll_returns_no_message_while_every_message_is_in_flight_or_delayed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.short-poll-returns-no-message-while-every-message-is-in-flight-or-delayed</summary>
[Category("AwsEvaluationSuite")]
public sealed class ShortPollReturnsNoMessageWhileEveryMessageIsInFlightOrDelayed
{
    private const string Check = "short-poll-returns-no-message-while-every-message-is-in-flight-or-delayed";

    /// <summary>
    /// A short poll returns no message while the queue's only messages are in flight or delayed;
    /// a visible message is returned alone, and an in-flight one made visible again is returned
    /// while the delayed one stays held.
    /// </summary>
    [Test]
    [DisplayName("sqs.short-poll-returns-no-message-while-every-message-is-in-flight-or-delayed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-hiddenpoll-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var runId = Guid.NewGuid().ToString("N")[..8];
        var (inflight, delayed, visible) = ($"inflight-{runId}", $"delayed-{runId}", $"visible-{runId}");
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = inflight });
        List<Message> got = [];
        var deadline = FidelityTime.StartNew();
        while (got.Count == 0 && deadline.Elapsed < TimeSpan.FromSeconds(60))
        {
            got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 5, VisibilityTimeout = 600,
            })).Messages ?? [];
        }

        Ensure(got.Select(m => m.Body).SequenceEqual([inflight]),
            $"taking the first message in flight gave [{string.Join(", ", got.Select(m => m.Body))}]");
        var receipt = got[0].ReceiptHandle;
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = delayed, DelaySeconds = 600 });
        await SettleCounts(sqs, url, (0, 1, 1));

        var hidden = await ShortPoll(sqs, url);
        Ensure(hidden.Count == 0, $"a short poll returned hidden messages: [{string.Join(", ", hidden.Select(m => m.Body))}]");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = visible });
        var bodies = await DrainShort(sqs, url);
        Ensure(bodies.SequenceEqual([visible]),
            $"short polls after the visible send returned [{string.Join(", ", bodies)}], expected only '{visible}'");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = receipt, VisibilityTimeout = 0 });
        bodies = await DrainShort(sqs, url);
        Ensure(bodies.SequenceEqual([inflight]),
            $"short polls after the in-flight message was made visible returned [{string.Join(", ", bodies)}], " +
            $"expected only '{inflight}'");
        await SettleCounts(sqs, url, (0, 0, 1));
    }

    /// <summary>One receive that waits for nothing: WaitTimeSeconds 0 on a queue with no receive wait.</summary>
    private static async Task<List<Message>> ShortPoll(AmazonSQSClient sqs, string url) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0 })).Messages ?? [];

    /// <summary>(visible, in flight, delayed) as GetQueueAttributes reports them.</summary>
    private static async Task<(int, int, int)> Counts(AmazonSQSClient sqs, string url)
    {
        var a = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible", "ApproximateNumberOfMessagesDelayed"],
        })).Attributes;
        return (int.Parse(a["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture),
            int.Parse(a["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture),
            int.Parse(a["ApproximateNumberOfMessagesDelayed"], CultureInfo.InvariantCulture));
    }

    /// <summary>Poll the approximate counts, which lag the sends, until they read ``want``.</summary>
    private static async Task SettleCounts(AmazonSQSClient sqs, string url, (int, int, int) want)
    {
        var deadline = FidelityTime.StartNew();
        (int, int, int) counts;
        while (true)
        {
            counts = await Counts(sqs, url);
            if (counts == want || deadline.Elapsed > TimeSpan.FromSeconds(90))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(counts == want, $"(visible, in flight, delayed) settled at {counts}, expected {want}");
    }

    /// <summary>
    /// Short-poll until a receive returns messages, delete them and return their bodies.
    /// A short poll samples a subset of servers, so one empty answer does not prove the queue empty.
    /// </summary>
    private static async Task<List<string>> DrainShort(AmazonSQSClient sqs, string url)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var msgs = await ShortPoll(sqs, url);
            foreach (var m in msgs)
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }

            if (msgs.Count > 0 || deadline.Elapsed > TimeSpan.FromSeconds(30))
            {
                return [.. msgs.Select(m => m.Body)];
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
