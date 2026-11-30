// Translated from behavioral/sns__sqs/check_fifo_topic_republish_with_reused_dedup_id_never_reaches_the_fifo_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-republish-with-reused-dedup-id-never-reaches-the-fifo-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicRepublishWithReusedDedupIdNeverReachesTheFifoQueue
{
    private const string Check = "fifo-topic-republish-with-reused-dedup-id-never-reaches-the-fifo-queue";

    private static readonly Regex Sequence = new(@"^\d{20,}$");

    /// <summary>
    /// A FIFO topic accepts a republish carrying an already-used MessageDeduplicationId but never
    /// delivers it to its FIFO queue subscriber, while the next message in the group arrives after it.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-republish-with-reused-dedup-id-never-reaches-the-fifo-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var @base = FidelityContext.UniqueName("sim2real-xsvc-dedup-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = @base + ".fifo", Attributes = new() { ["FifoTopic"] = "true" }, Tags = [new() { Key = "sim2real", Value = "sns-fifo-dedup" }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = @base + "-q.fifo", Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(queueUrl), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = await QueueArn(ctx, queueUrl);
        await AllowTopic(ctx, queueUrl, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var reused = FidelityContext.UniqueName("dedup-");
        var first = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "first", MessageGroupId = "ledger", MessageDeduplicationId = reused });
        var repeat = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "repeat", MessageGroupId = "ledger", MessageDeduplicationId = reused });
        var fresh = FidelityContext.UniqueName("dedup-");
        var after = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "after", MessageGroupId = "ledger", MessageDeduplicationId = fresh });
        foreach (var (label, resp) in new[] { ("first", first), ("repeat", repeat), ("after", after) })
        {
            Ensure(LowercaseUuid.IsMatch(resp.MessageId ?? ""), $"the {label} publish MessageId {Py.Repr(resp.MessageId)} is not a lowercase UUID");
            Ensure(Sequence.IsMatch(resp.SequenceNumber ?? ""), $"the {label} publish SequenceNumber {Py.Repr(resp.SequenceNumber)} is not 20+ digits");
        }

        Ensure(repeat.MessageId == first.MessageId, "the republish with a reused deduplication id returned a MessageId other than the first's");
        Ensure(after.MessageId != first.MessageId, "a fresh deduplication id reused a MessageId");

        // One group is delivered in order, so a delivered repeat would precede "after".
        var seen = await DrainUntil(ctx, queueUrl, "after", 120.0);
        var bodies = seen.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["first", "after"]), $"queue received {Py.Repr(bodies)}; the reused deduplication id should be delivered once");
        var groups = seen.Select(m => m.Attributes.GetValueOrDefault("MessageGroupId")).ToHashSet();
        Ensure(groups.SetEquals(["ledger"]), $"delivered under message groups {Py.Repr(groups.Select(g => g ?? "None").Order(StringComparer.Ordinal).ToList())}");
        var dedups = seen.Select(m => m.Attributes.GetValueOrDefault("MessageDeduplicationId")).ToList();
        Ensure(dedups.SequenceEqual([reused, fresh]), $"deliveries carry MessageDeduplicationIds {Py.Repr(dedups)}, not the ids each was published with");

        // Both counters settle to zero once the two deliveries are deleted; a held copy keeps one up.
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        var budget = BudgetS(ctx, 60.0);
        Dictionary<string, string> counts;
        while (true)
        {
            counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = names })).Attributes;
            if (names.All(n => counts[n] == "0") || deadline.Elapsed > TimeSpan.FromSeconds(budget))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(names.All(n => counts[n] == "0"), $"queue still counts {Py.Repr(counts)} after 'after'");
    }

    /// <summary>A wait bounded by <paramref name="capS"/> and by the runner's remaining time less <paramref name="reserveS"/>, at least 1 s.</summary>
    private static double BudgetS(FidelityContext ctx, double capS, double reserveS = 0.0) =>
        Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - reserveS));

    /// <summary>Receive and delete every message until one with <paramref name="lastBody"/> arrives, in arrival order.</summary>
    private static async Task<List<Message>> DrainUntil(FidelityContext ctx, string url, string lastBody, double budgetS)
    {
        var sqs = ctx.Sqs;
        var seen = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            foreach (var m in got)
            {
                seen.Add(m);
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }

            if (seen.Any(m => m.Body == lastBody))
            {
                return seen;
            }
        }

        throw Fail($"{Py.Repr(lastBody)} never reached the queue in {budgetS:F0}s; bodies seen: " +
                   $"{Py.Repr(seen.Select(m => m.Body).ToList())}");
    }
}
