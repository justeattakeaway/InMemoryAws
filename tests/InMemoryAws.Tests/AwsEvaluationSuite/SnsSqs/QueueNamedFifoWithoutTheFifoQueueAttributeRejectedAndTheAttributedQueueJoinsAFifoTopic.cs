// Translated from behavioral/sns__sqs/check_queue_named_fifo_without_the_fifo_queue_attribute_rejected_and_the_attributed_queue_joins_a_fifo_topic.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.queue-named-fifo-without-the-fifo-queue-attribute-rejected-and-the-attributed-queue-joins-a-fifo-topic</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueueNamedFifoWithoutTheFifoQueueAttributeRejectedAndTheAttributedQueueJoinsAFifoTopic
{
    private const string Tag = "fifo-attr";

    /// <summary>
    /// A queue name ending in .fifo is refused unless FifoQueue is true; with it set, the queue
    /// reports FifoQueue true and takes a FIFO topic's single-group messages in publish order.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.queue-named-fifo-without-the-fifo-queue-attribute-rejected-and-the-attributed-queue-joins-a-fifo-topic")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-xsvc-fq");
        var queueName = $"{stem}.fifo";

        var (code, message) = await Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queueName, Tags = new() { ["sim2real"] = Tag } }));
        Ensure((code, message) == ("InvalidParameterValue", "Can only include alphanumeric characters, hyphens, or underscores. 1 to 80 in length"),
            $"a .fifo name without FifoQueue answered {Py.Repr((code, message))}");
        (code, message) = await Refusal(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = queueName }));
        Ensure((code, message) == ("AWS.SimpleQueueService.NonExistentQueue", "The specified queue does not exist."),
            $"the refused queue's name answered {Py.Repr((code, message))}");

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = $"{stem}.fifo", Attributes = new() { ["FifoTopic"] = "true" }, Tags = [new() { Key = "sim2real", Value = Tag }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));
        var queueArn = $"arn:{topicArn.Split(':')[1]}:sqs:{ctx.Region}:{ctx.Account}:{queueName}";
        // The legal neighbour: the identical name, now with FifoQueue set.
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName, Attributes = new() { ["FifoQueue"] = "true", ["Policy"] = TopicOnlyPolicy(queueArn, topicArn) },
            Tags = new() { ["sim2real"] = Tag },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["FifoQueue", "QueueArn"] })).Attributes;
        Ensure(attrs.GetValueOrDefault("FifoQueue") == "true", $"FifoQueue read back as {Py.Repr(attrs.GetValueOrDefault("FifoQueue"))}");
        Ensure(attrs["QueueArn"] == queueArn, "the queue ARN differs from the one built from its name");

        await Subscribe(ctx, topicArn, queueArn);

        var bodies = Enumerable.Range(1, 3).Select(i => $"step-{i}").ToList();
        for (var i = 0; i < bodies.Count; i++)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = bodies[i], MessageGroupId = "only", MessageDeduplicationId = $"dedup-{i}" });
        }

        var got = await Collect(ctx, url, bodies.Count);
        Ensure(got.SequenceEqual(bodies), $"the FIFO queue received {Py.Repr(got)}, expected publish order {Py.Repr(bodies)}");
    }

    /// <summary>Receive from <paramref name="url"/> until <paramref name="want"/> messages arrived, in receive order.</summary>
    private static async Task<List<string>> Collect(FidelityContext ctx, string url, int want, double deadlineS = 90.0)
    {
        var seen = new List<string>();
        var end = FidelityTime.StartNew();
        while (seen.Count < want)
        {
            Ensure(end.Elapsed.TotalSeconds <= deadlineS, $"only {seen.Count} of {want} notifications arrived in {deadlineS}s");
            foreach (var m in await ReceiveAndDelete(ctx, url, waitSeconds: 10))
            {
                seen.Add((string)JsonNode.Parse(m.Body)!["Message"]!);
            }
        }

        return seen;
    }
}
