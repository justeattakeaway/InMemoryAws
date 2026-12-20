// Translated from behavioral/sns__sqs/check_fifo_topic_attribute_true_in_upper_case_creates_a_fifo_topic_that_delivers_in_group_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-attribute-true-in-upper-case-creates-a-fifo-topic-that-delivers-in-group-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicAttributeTrueInUpperCaseCreatesAFifoTopicThatDeliversInGroupOrder
{
    /// <summary>
    /// CreateTopic reads the FifoTopic value TRUE as true: the topic reads back FifoTopic "true",
    /// refuses an ungrouped publish, and fans a group out to a FIFO queue in publish order.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-attribute-true-in-upper-case-creates-a-fifo-topic-that-delivers-in-group-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var name = FidelityContext.UniqueName("sim2real-xsvc-uptopic-") + ".fifo";
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["FifoTopic"] = "TRUE" }, Tags = [new() { Key = "sim2real", Value = name }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        var attrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes ?? [];
        var readBack = (attrs.GetValueOrDefault("FifoTopic"), attrs.GetValueOrDefault("ContentBasedDeduplication"));
        Ensure(readBack == ("true", "false"),
            $"FifoTopic and ContentBasedDeduplication read back as {Py.Repr(readBack)}");

        var (url, queueArn) = await FifoQueue(ctx, topicArn);
        await Subscribe(ctx, topicArn, queueArn);

        var got = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "ungrouped" }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: The MessageGroupId parameter is required for FIFO topics"),
            $"an ungrouped publish to the topic was answered {Py.Repr(got)}");

        const string group = "orders-7";
        var bodies = Enumerable.Range(1, 4).Select(i => $"step-{i}").ToList();
        for (var i = 1; i <= bodies.Count; i++)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = bodies[i - 1], MessageGroupId = group, MessageDeduplicationId = $"dedup-{i}",
            });
        }

        var received = await DrainCount(ctx, url, bodies.Count);
        var delivered = received.Select(m => (string?)JsonNode.Parse(m.Body)!["Message"]).ToList();
        Ensure(delivered.SequenceEqual(bodies), $"the FIFO queue received {Py.Repr(delivered)}, published {Py.Repr(bodies)}");
        var groups = received.Select(m => m.Attributes?.GetValueOrDefault("MessageGroupId")).ToHashSet();
        Ensure(groups.SetEquals([group]), $"delivered MessageGroupId values were {Py.Repr(groups)}, expected {Py.Repr(group)}");
        var topics = received.Select(m => (string?)JsonNode.Parse(m.Body)!["TopicArn"]).ToHashSet();
        Ensure(topics.SetEquals([topicArn]), $"envelopes named topics {Py.Repr(topics.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>A FIFO queue whose policy lets only this topic send to it.</summary>
    private static async Task<(string Url, string Arn)> FifoQueue(FidelityContext ctx, string topicArn)
    {
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-xsvc-upq-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = name },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = await QueueArn(ctx, url);
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    /// <summary>Receive and delete until <paramref name="want"/> messages arrived, in receive order; fail past the budget.</summary>
    private static async Task<List<Message>> DrainCount(FidelityContext ctx, string url, int want, double budgetS = 90.0)
    {
        var sqs = ctx.Sqs;
        var got = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (got.Count < want)
        {
#pragma warning disable CS0618 // The check deliberately uses the legacy AttributeNames parameter.
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, AttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
#pragma warning restore CS0618
            foreach (var msg in batch)
            {
                got.Add(msg);
                await sqs.DeleteMessageAsync(url, msg.ReceiptHandle);
            }

            if (got.Count < want && deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{got.Count} of {want} notifications arrived in {budgetS:0}s");
            }
        }

        return got;
    }
}
