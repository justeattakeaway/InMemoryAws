// Translated from behavioral/sns__sqs/check_fifo_topic_deduplication_withholds_the_duplicate_from_a_standard_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-deduplication-withholds-the-duplicate-from-a-standard-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicDeduplicationWithholdsTheDuplicateFromAStandardQueue
{
    private const string Check = "fifo-topic-deduplication-withholds-the-duplicate-from-a-standard-queue";

    /// <summary>
    /// A FIFO topic drops a second publish that reuses a deduplication ID, so a standard queue
    /// subscriber never receives it, while both messages with distinct IDs arrive there and in a FIFO twin.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-deduplication-withholds-the-duplicate-from-a-standard-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-xsvc-dedupstd-", Check, fifo: true, attributes: new() { ["ContentBasedDeduplication"] = "false" });
        var fifoUrl = await RawQueue(ctx, topic, fifo: true);
        var stdUrl = await RawQueue(ctx, topic, fifo: false);

        var tag = Guid.NewGuid().ToString("N")[..12];
        var (first, duplicate, last) = ($"first-{tag}", $"duplicate-{tag}", $"last-{tag}");
        var reused = $"dedup-{tag}";
        foreach (var (body, dedup) in new[] { (first, reused), (duplicate, reused), (last, $"other-{tag}") })
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body, MessageGroupId = "g1", MessageDeduplicationId = dedup });
        }

        var (_, fifoBodies) = await CollectUntil(ctx, fifoUrl, [first, last]);
        Ensure(fifoBodies.SequenceEqual([first, last]),
            $"the FIFO twin received {Py.Repr(fifoBodies)}, expected [{Py.Repr(first)}, {Py.Repr(last)}] in order");

        var (latency, stdBodies) = await CollectUntil(ctx, stdUrl, [first, last]);
        // Hold the duplicate's absence over a window sized from the delivery just measured.
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            stdBodies.AddRange(await Drain(ctx, stdUrl));
        }

        Ensure(!stdBodies.Contains(duplicate), $"the standard queue received the deduplicated publish: {Py.Repr(stdBodies)}");
        Ensure(stdBodies.ToHashSet().SetEquals([first, last]),
            $"the standard queue received {Py.Repr(stdBodies.Distinct().Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(new[] { first, last }.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>A raw-delivery queue subscription of <paramref name="topicArn"/>; its policy admits only that topic.</summary>
    private static async Task<string> RawQueue(FidelityContext ctx, string topicArn, bool fifo)
    {
        var (url, arn) = await CreateQueue(ctx, "sim2real-xsvc-dedupstd-q-", Check, topicArn, fifo);
        await Subscribe(ctx, topicArn, arn, new() { ["RawMessageDelivery"] = "true" });
        return url;
    }

    /// <summary>Bodies of whatever one short receive hands out, deleting each.</summary>
    private static async Task<List<string>> Drain(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url)).Select(m => m.Body).ToList();

    /// <summary>(seconds, bodies) once every body in <paramref name="want"/> has arrived; raises at the budget.</summary>
    private static async Task<(double Seconds, List<string> Bodies)> CollectUntil(FidelityContext ctx, string url, HashSet<string> want, double budgetS = 120.0)
    {
        var start = FidelityTime.StartNew();
        var bodies = new List<string>();
        while (!want.IsSubsetOf(bodies))
        {
            if (start.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"after {budgetS} s the queue held {Py.Repr(bodies)}, missing " +
                           $"{Py.Repr(want.Except(bodies).Order(StringComparer.Ordinal).ToList())}");
            }

            bodies.AddRange(await Drain(ctx, url));
        }

        return (start.Elapsed.TotalSeconds, bodies);
    }
}
