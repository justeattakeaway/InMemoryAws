// Translated from behavioral/sns__sqs/check_dedup_id_reused_across_groups_survives_only_when_topic_and_queue_scope_it_per_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.dedup-id-reused-across-groups-survives-only-when-topic-and-queue-scope-it-per-group</summary>
[Category("AwsEvaluationSuite")]
public sealed class DedupIdReusedAcrossGroupsSurvivesOnlyWhenTopicAndQueueScopeItPerGroup
{
    private const string Check = "dedup-id-reused-across-groups-survives-only-when-topic-and-queue-scope-it-per-group";

    /// <summary>
    /// A MessageDeduplicationId reused in a second message group is dropped by a Topic-scoped FIFO
    /// topic, and by a queue-scoped FIFO queue the id is forwarded to; it survives only when both the
    /// topic and the queue scope deduplication to the message group.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.dedup-id-reused-across-groups-survives-only-when-topic-and-queue-scope-it-per-group")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var (topicWide, wideQueue) = await Wire(ctx, "Topic", "messageGroup");
        var (perGroup, groupQueue) = await Wire(ctx, "MessageGroup", "messageGroup");
        var (perGroupQ, queueWide) = await Wire(ctx, "MessageGroup", "queue");

        foreach (var (arn, label) in new[] { (topicWide, "Topic"), (perGroup, "MessageGroup"), (perGroupQ, "MessageGroup") })
        {
            var scope = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes.GetValueOrDefault("FifoThroughputScope");
            Ensure(scope == label, $"topic created with scope {Py.Repr(label)} reports {Py.Repr(scope)}");
        }

        var shared = FidelityContext.UniqueName("dedup-");
        foreach (var arn in new[] { topicWide, perGroup, perGroupQ })
        {
            var sent = new List<PublishResponse>
            {
                await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = "east-1", MessageGroupId = "east", MessageDeduplicationId = shared }),
                await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = "west-1", MessageGroupId = "west", MessageDeduplicationId = shared }),
                // The group's next message is the barrier: a delivered west-1 would arrive before it.
                await sns.PublishAsync(new PublishRequest
                {
                    TopicArn = arn, Message = "west-2", MessageGroupId = "west", MessageDeduplicationId = FidelityContext.UniqueName("dedup-"),
                }),
            };
            foreach (var resp in sent)
            {
                Ensure(LowercaseUuid.IsMatch(resp.MessageId ?? ""), $"Publish MessageId {Py.Repr(resp.MessageId)} is not a lowercase UUID");
            }
        }

        var wide = await ByGroup(ctx, wideQueue, ["east-1", "west-2"], 120.0);
        Ensure(Py.Equal(wide, Groups(("east", ["east-1"]), ("west", ["west-2"]))),
            $"a Topic-scoped topic delivered {Py.Repr(wide)}; the id reused in group 'west' should be dropped");
        var queueScoped = await ByGroup(ctx, queueWide, ["east-1", "west-2"], 120.0);
        Ensure(Py.Equal(queueScoped, Groups(("east", ["east-1"]), ("west", ["west-2"]))),
            $"a queue-scoped queue kept {Py.Repr(queueScoped)}; the forwarded reused id should be dropped");
        var scoped = await ByGroup(ctx, groupQueue, ["east-1", "west-2"], 120.0);
        Ensure(Py.Equal(scoped, Groups(("east", ["east-1"]), ("west", ["west-1", "west-2"]))),
            $"group scope at both ends delivered {Py.Repr(scoped)}; each group should keep its own copy");
    }

    private static Dictionary<string, List<string>> Groups(params (string Group, List<string> Bodies)[] groups) =>
        groups.ToDictionary(g => g.Group, g => g.Bodies);

    /// <summary>A FIFO topic of <paramref name="scope"/> raw-delivering to a FIFO queue of <paramref name="queueScope"/>: (ARN, URL).</summary>
    private static async Task<(string TopicArn, string Url)> Wire(FidelityContext ctx, string scope, string queueScope)
    {
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var @base = FidelityContext.UniqueName("sim2real-xsvc-scope-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = @base + ".fifo",
            Attributes = new() { ["FifoTopic"] = "true", ["FifoThroughputScope"] = scope },
            Tags = [new() { Key = "sim2real", Value = "sns-fifo-dedup-scope" }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = @base + "-q.fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["DeduplicationScope"] = queueScope },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = await QueueArn(ctx, url);
        await AllowTopic(ctx, url, arn, topicArn);
        await Subscribe(ctx, topicArn, arn, new() { ["RawMessageDelivery"] = "true" });
        return (topicArn, url);
    }

    /// <summary>Bodies per message group, received and deleted until every <paramref name="closing"/> body has arrived.</summary>
    private static async Task<Dictionary<string, List<string>>> ByGroup(FidelityContext ctx, string url, HashSet<string> closing, double budgetS)
    {
        var sqs = ctx.Sqs;
        var groups = new Dictionary<string, List<string>>();
        var arrived = new HashSet<string>();
        var deadline = FidelityTime.StartNew();
        while (!closing.IsSubsetOf(arrived))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"closing messages {Py.Repr(closing.Except(arrived).Order(StringComparer.Ordinal).ToList())} missing; got {Py.Repr(groups)}");
            }

            var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
            foreach (var m in messages)
            {
                var group = m.Attributes["MessageGroupId"];
                if (!groups.TryGetValue(group, out var bodies))
                {
                    groups[group] = bodies = [];
                }

                bodies.Add(m.Body);
                arrived.Add(m.Body);
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }
        }

        return groups;
    }
}
