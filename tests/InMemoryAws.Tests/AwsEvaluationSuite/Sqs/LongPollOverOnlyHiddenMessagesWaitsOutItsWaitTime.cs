// Translated from behavioral/sqs/check_long_poll_over_only_hidden_messages_waits_out_its_wait_time.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.long-poll-over-only-hidden-messages-waits-out-its-wait-time</summary>
[Category("AwsEvaluationSuite")]
public sealed class LongPollOverOnlyHiddenMessagesWaitsOutItsWaitTime
{
    private const string Check = "long-poll-over-only-hidden-messages-waits-out-its-wait-time";
    private const int WaitS = 10;

    /// <summary>
    /// A long poll of a queue whose only messages are in flight or delayed answers empty only once
    /// its wait time expires, and a message that is visible is returned without the hidden ones.
    /// </summary>
    [Test]
    [DisplayName("sqs.long-poll-over-only-hidden-messages-waits-out-its-wait-time")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [Category(ApplyDefaultCategoryAttribute.TimeBasedCategoryName)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-lphid-"),
            Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = "0" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "held-in-flight" });
        List<Message> taken = [];
        var deadline = FidelityTime.StartNew();
        var limit = Remaining(ctx, 30);
        while (taken.Count == 0 && deadline.Elapsed < limit)
        {
            taken = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2, VisibilityTimeout = 600,
            })).Messages ?? [];
        }

        Ensure(taken.Select(m => m.Body).SequenceEqual(["held-in-flight"]),
            $"the first message was never received; got [{string.Join(", ", taken.Select(m => m.Body))}]");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "held-by-delay", DelaySeconds = 600 });
        var hidden = new Dictionary<string, string>
        {
            ["ApproximateNumberOfMessages"] = "0",
            ["ApproximateNumberOfMessagesDelayed"] = "1",
            ["ApproximateNumberOfMessagesNotVisible"] = "1",
        };
        var counts = await Counters(ctx, sqs, url, hidden);
        Ensure(SameCounts(counts, hidden), $"queue counters were {Show(counts)}, expected {Show(hidden)}");

        var started = FidelityTime.StartNew();
        var empty = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = WaitS,
        })).Messages ?? [];
        var elapsed = started.Elapsed.TotalSeconds;
        Ensure(empty.Count == 0,
            $"a long poll over only hidden messages returned [{string.Join(", ", empty.Select(m => m.Body))}]");

        // The caller's clock spans the whole server-side wait, so 1 s covers clock granularity only.
        Ensure(elapsed >= WaitS - 1,
            $"the empty long poll answered after {elapsed:F1}s; an empty answer comes only once the " +
            $"{WaitS}s wait time expires");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "visible" });
        List<Message> got = [];
        deadline = FidelityTime.StartNew();
        limit = Remaining(ctx, 40);
        while (got.Count == 0 && deadline.Elapsed < limit)
        {
            got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = WaitS,
            })).Messages ?? [];
        }

        Ensure(got.Select(m => m.Body).SequenceEqual(["visible"]),
            $"the long poll returned [{string.Join(", ", got.Select(m => m.Body))}]; expected only the visible message");
    }

    /// <summary>Seconds a wait may take: ``cap_s``, or less when the runner has less time left.</summary>
    private static TimeSpan Remaining(FidelityContext ctx, double capS) =>
        TimeSpan.FromSeconds(Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0)));

    /// <summary>Poll the queue's approximate counters until they equal ``want``; return the last read.</summary>
    private static async Task<Dictionary<string, string>> Counters(FidelityContext ctx, AmazonSQSClient sqs, string url, Dictionary<string, string> want)
    {
        var counts = new Dictionary<string, string>();
        var deadline = FidelityTime.StartNew();
        var limit = Remaining(ctx, 60);
        while (deadline.Elapsed < limit)
        {
            counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = [.. want.Keys.Order(StringComparer.Ordinal)],
            })).Attributes;
            if (SameCounts(counts, want))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        return counts;
    }

    private static bool SameCounts(Dictionary<string, string> got, Dictionary<string, string> want) =>
        got.Count == want.Count && want.All(kv => got.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private static string Show(Dictionary<string, string> attrs) =>
        "{" + string.Join(", ", attrs.Select(kv => $"'{kv.Key}': '{kv.Value}'")) + "}";
}
