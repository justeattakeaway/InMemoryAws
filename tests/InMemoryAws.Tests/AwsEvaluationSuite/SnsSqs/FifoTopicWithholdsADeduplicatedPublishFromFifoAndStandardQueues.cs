// Translated from behavioral/sns__sqs/check_fifo_topic_withholds_a_deduplicated_publish_from_fifo_and_standard_queues.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-withholds-a-deduplicated-publish-from-fifo-and-standard-queues</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicWithholdsADeduplicatedPublishFromFifoAndStandardQueues
{
    private const string Check = "fifo-topic-withholds-a-deduplicated-publish-from-fifo-and-standard-queues";

    private const double ReceiveWaitS = 90;

    /// <summary>
    /// A FIFO topic drops a publish that reuses a deduplication id within the interval: neither its
    /// FIFO nor its standard queue subscriber receives it, while the publishes around it arrive.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-withholds-a-deduplicated-publish-from-fifo-and-standard-queues")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var (stdUrl, stdArn) = await CreateQueue(ctx, "sim2real-xsvc-dd-", Check);
        var (fifoUrl, fifoArn) = await CreateQueue(ctx, "sim2real-xsvc-dd-", Check, fifo: true);
        var topic = await CreateTopic(ctx, "sim2real-xsvc-dd-", Check, fifo: true);
        foreach (var (url, arn) in new[] { (stdUrl, stdArn), (fifoUrl, fifoArn) })
        {
            // The Python's statement carries Sid "FifoTopicDelivers"; it changes nothing delivery reads.
            await AllowTopic(ctx, url, arn, topic);
            await Subscribe(ctx, topic, arn);
        }

        var reused = FidelityContext.UniqueName("dedup-");
        var first = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = "first", MessageGroupId = "g", MessageDeduplicationId = reused });
        var repeat = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = "repeat", MessageGroupId = "g", MessageDeduplicationId = reused });
        Ensure(repeat.MessageId == first.MessageId,
            "a publish reusing a deduplication id should answer with the original MessageId; " +
            $"the ids matched: {(repeat.MessageId == first.MessageId ? "True" : "False")}");
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = "after", MessageGroupId = "g", MessageDeduplicationId = FidelityContext.UniqueName("dedup-") });

        // FIFO order within the group is the barrier: a delivered repeat would precede "after".
        var (onFifo, latency) = await Until(ctx, fifoUrl, "after");
        Ensure(onFifo.SequenceEqual(["first", "after"]), $"the FIFO queue received {Py.Repr(onFifo)} in order");

        var (onStd, stdLatency) = await Until(ctx, stdUrl, "after");
        var window = Math.Max(10.0, 3 * Math.Max(latency, stdLatency));
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(window))
        {
            onStd.AddRange(await Bodies(ctx, stdUrl));
            onFifo.AddRange(await Bodies(ctx, fifoUrl));
        }

        var sortedStd = onStd.Order(StringComparer.Ordinal).ToList();
        Ensure(sortedStd.SequenceEqual(["after", "first"]), $"the standard queue received {Py.Repr(sortedStd)} over a {window:F0}s window");
        Ensure(onFifo.SequenceEqual(["first", "after"]), $"the FIFO queue later received {Py.Repr(onFifo.Skip(2).ToList())}");
    }

    /// <summary>One receive's notification bodies, in receive order; each is deleted.</summary>
    private static async Task<List<string>> Bodies(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url)).Select(m => (string)JsonNode.Parse(m.Body)!["Message"]!).ToList();

    /// <summary>Bodies received until <paramref name="last"/> arrives, and the seconds that took.</summary>
    private static async Task<(List<string> Seen, double Seconds)> Until(FidelityContext ctx, string url, string last)
    {
        var started = FidelityTime.StartNew();
        var seen = new List<string>();
        while (!seen.Contains(last))
        {
            Ensure(started.Elapsed < TimeSpan.FromSeconds(ReceiveWaitS), $"{Py.Repr(last)} did not arrive in {ReceiveWaitS}s; received {Py.Repr(seen)}");
            seen.AddRange(await Bodies(ctx, url));
        }

        return (seen, started.Elapsed.TotalSeconds);
    }
}
