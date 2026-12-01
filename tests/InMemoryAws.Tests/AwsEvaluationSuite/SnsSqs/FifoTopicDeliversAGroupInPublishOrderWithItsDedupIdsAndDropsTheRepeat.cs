// Translated from behavioral/sns__sqs/check_fifo_topic_delivers_a_group_in_publish_order_with_its_dedup_ids_and_drops_the_repeat.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-delivers-a-group-in-publish-order-with-its-dedup-ids-and-drops-the-repeat</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicDeliversAGroupInPublishOrderWithItsDedupIdsAndDropsTheRepeat
{
    private const string Check = "fifo-topic-delivers-a-group-in-publish-order-with-its-dedup-ids-and-drops-the-repeat";

    /// <summary>
    /// A FIFO topic delivers one message group to a raw FIFO queue in publish order, carrying each
    /// publish's MessageGroupId and MessageDeduplicationId, and a repeat of an earlier
    /// deduplication id is accepted by Publish but never delivered.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-delivers-a-group-in-publish-order-with-its-dedup-ids-and-drops-the-repeat")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-xsvc-fifoorder-");

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = $"{name}.fifo",
            Attributes = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "false" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = $"{name}.fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "false" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = await QueueArn(ctx, url);
        await AllowTopic(ctx, url, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var group = FidelityContext.UniqueName("grp-");
        (string Body, string Dedup)[] plan = [("first", "dedup-a"), ("second", "dedup-b"), ("repeat-of-first", "dedup-a"), ("third", "dedup-c")];
        var sequence = new List<System.Numerics.BigInteger>();
        foreach (var (body, dedup) in plan)
        {
            var resp = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body, MessageGroupId = group, MessageDeduplicationId = dedup });
            sequence.Add(System.Numerics.BigInteger.Parse(resp.SequenceNumber, System.Globalization.CultureInfo.InvariantCulture));
        }

        var distinct = new[] { sequence[0], sequence[1], sequence[3] };
        Ensure(distinct.SequenceEqual(distinct.Order()) && distinct.Distinct().Count() == 3,
            $"Publish sequence numbers for distinct messages were not increasing: [{string.Join(", ", sequence)}]");

        // Group order makes "third" a barrier: a delivered repeat, published before it, would precede it.
        var got = await DrainUntil(ctx, url, "third");
        var delivered = got.Select(m => (m.Body, m.Attributes.GetValueOrDefault("MessageGroupId"), m.Attributes.GetValueOrDefault("MessageDeduplicationId"))).ToList();
        var expected = new List<(string, string?, string?)> { ("first", group, "dedup-a"), ("second", group, "dedup-b"), ("third", group, "dedup-c") };
        Ensure(delivered.SequenceEqual(expected), $"queue received {Py.Repr(delivered)}, expected {Py.Repr(expected)}");

        var left = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        Ensure(left.Count == 0, $"messages after the group drained: {Py.Repr(left.Select(m => m.Body).ToList())}");
    }

    /// <summary>Receive and delete in arrival order until <paramref name="lastBody"/> arrives; returns every message.</summary>
    private static async Task<List<Message>> DrainUntil(FidelityContext ctx, string url, string lastBody, double budgetS = 90.0)
    {
        var sqs = ctx.Sqs;
        var seen = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (!seen.Any(m => m.Body == lastBody))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{Py.Repr(lastBody)} not delivered within {budgetS}s; got {Py.Repr(seen.Select(m => m.Body).ToList())}");
            }

            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5,
                MessageSystemAttributeNames = ["MessageGroupId", "MessageDeduplicationId"],
            })).Messages ?? [];
            foreach (var msg in batch)
            {
                seen.Add(msg);
                await sqs.DeleteMessageAsync(url, msg.ReceiptHandle);
            }
        }

        return seen;
    }
}
