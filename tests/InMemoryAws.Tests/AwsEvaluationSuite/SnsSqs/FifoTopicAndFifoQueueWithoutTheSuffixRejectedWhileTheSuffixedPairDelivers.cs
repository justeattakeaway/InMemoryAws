// Translated from behavioral/sns__sqs/check_fifo_topic_and_fifo_queue_without_the_suffix_rejected_while_the_suffixed_pair_delivers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-and-fifo-queue-without-the-suffix-rejected-while-the-suffixed-pair-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicAndFifoQueueWithoutTheSuffixRejectedWhileTheSuffixedPairDelivers
{
    private static List<SnsTag> TagList() => [new() { Key = "sim2real", Value = "fifo-suffix-pair" }];

    /// <summary>
    /// A FIFO topic and a FIFO queue are each refused a name without the .fifo suffix, and
    /// the same names with the suffix form a topic-to-queue pair that delivers a grouped message.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-and-fifo-queue-without-the-suffix-rejected-while-the-suffixed-pair-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var @base = FidelityContext.UniqueName("sim2real-xsvc-sfx");

        var (code, message) = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = @base, Attributes = new() { ["FifoTopic"] = "true" }, Tags = TagList(),
        }));
        Ensure((code, message) == ("InvalidParameter", "Invalid parameter: Topic Name"),
            $"a FIFO topic named without .fifo answered {Py.Repr((code, message))}");
        (code, message) = await Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = @base, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = "fifo-suffix-pair" },
        }));
        (string?, string?) expectedQueueRefusal = (
            "InvalidParameterValue",
            "The name of a FIFO queue can only include alphanumeric characters, hyphens, or " +
            "underscores, must end with .fifo suffix and be 1 to 80 in length.");
        Ensure((code, message) == expectedQueueRefusal, $"a FIFO queue named without .fifo answered {Py.Repr((code, message))}");

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = $"{@base}.fifo", Attributes = new() { ["FifoTopic"] = "true" }, Tags = TagList(),
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));
        var partition = topicArn.Split(':')[1];
        var queueName = $"{@base}.fifo";
        var queueArn = $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{queueName}";
        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Attributes = new() { ["FifoQueue"] = "true", ["Policy"] = TopicOnlyPolicy(queueArn, topicArn) },
            Tags = new() { ["sim2real"] = "fifo-suffix-pair" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(queueUrl), QueueGone));

        // The refused unsuffixed names left nothing behind: neither resource answers by that name.
        var unsuffixedTopic = topicArn[..^".fifo".Length];
        (code, message) = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = unsuffixedTopic }));
        Ensure((code, message) == ("NotFound", "Topic does not exist"),
            $"reading the refused unsuffixed topic answered {Py.Repr((code, message))}");
        (code, message) = await Refusal(() => sqs.GetQueueUrlAsync(@base));
        Ensure((code, message) == ("AWS.SimpleQueueService.NonExistentQueue", "The specified queue does not exist."),
            $"looking up the refused unsuffixed queue answered {Py.Repr((code, message))}");

        await Subscribe(ctx, topicArn, queueArn);

        var body = $"suffixed-pair-{@base}";
        var published = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body, MessageGroupId = "g1", MessageDeduplicationId = "d1" });
        var msg = await DrainOne(ctx, queueUrl);
        var envelope = JsonNode.Parse(msg.Body)!;
        Ensure((string?)envelope["Message"] == body, $"delivered Message was {Py.Repr((string?)envelope["Message"])}");
        Ensure((string?)envelope["MessageId"] == published.MessageId, "the delivered envelope's MessageId differs from the one Publish returned");
        Ensure((string?)envelope["TopicArn"] == topicArn, "the envelope names a topic other than the .fifo one");
        Ensure(msg.Attributes["MessageGroupId"] == "g1",
            $"the queue saw MessageGroupId {Py.Repr(msg.Attributes.GetValueOrDefault("MessageGroupId"))}, expected 'g1'");
    }

    /// <summary>Long-poll <paramref name="url"/> until one message arrives, raising when the deadline passes.</summary>
    private static async Task<Message> DrainOne(FidelityContext ctx, string url, double deadlineS = 90.0)
    {
        var end = FidelityTime.StartNew();
        while (end.Elapsed < TimeSpan.FromSeconds(deadlineS))
        {
            var got = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            if (got.Count > 0)
            {
                return got[0];
            }
        }

        throw Fail($"no notification reached the FIFO queue within {deadlineS}s");
    }
}
