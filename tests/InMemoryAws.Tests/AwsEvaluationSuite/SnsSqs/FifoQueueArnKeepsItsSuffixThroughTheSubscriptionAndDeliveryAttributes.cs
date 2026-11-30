// Translated from behavioral/sns__sqs/check_fifo_queue_arn_keeps_its_suffix_through_the_subscription_and_delivery_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-queue-arn-keeps-its-suffix-through-the-subscription-and-delivery-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoQueueArnKeepsItsSuffixThroughTheSubscriptionAndDeliveryAttributes
{
    /// <summary>
    /// A FIFO queue created with FifoQueue true keeps its .fifo name in its URL, ARN and the SNS
    /// subscription endpoint, and delivery carries the published group and deduplication ids.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-queue-arn-keeps-its-suffix-through-the-subscription-and-delivery-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-xsvc-fqa") + ".fifo";

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["FifoTopic"] = "true" }, Tags = [new() { Key = "sim2real", Value = "fifo-arn" }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));
        var expectedArn = $"arn:{topicArn.Split(':')[1]}:sqs:{ctx.Region}:{ctx.Account}:{name}";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["Policy"] = TopicOnlyPolicy(expectedArn, topicArn) },
            Tags = new() { ["sim2real"] = "fifo-arn" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        Ensure(url.EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal),
            $"the queue URL path does not end in /<account>/{name}: {Py.Repr(url.Split('/')[^1])}");
        var queueArn = await QueueArn(ctx, url);
        Ensure(queueArn == expectedArn, "QueueArn is not arn:<partition>:sqs:<region>:<account>:<name>");

        var sub = await Subscribe(ctx, topicArn, queueArn);
        var subAttrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(subAttrs["Endpoint"] == queueArn, "the subscription endpoint is not the .fifo queue ARN");
        Ensure(subAttrs["Protocol"] == "sqs", $"subscription protocol is {Py.Repr(subAttrs["Protocol"])}");
        Ensure(subAttrs["PendingConfirmation"] == "false",
            $"an SQS subscription reported PendingConfirmation {Py.Repr(subAttrs["PendingConfirmation"])}");

        var sent = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "carry-ids", MessageGroupId = "grp-a", MessageDeduplicationId = "dup-a" });
        Ensure(!string.IsNullOrEmpty(sent.SequenceNumber), "a FIFO topic publish returned no SequenceNumber");
        var msg = await FirstMessage(ctx, url);
        var system = msg.Attributes ?? [];
        Ensure(system.GetValueOrDefault("MessageGroupId") == "grp-a",
            $"delivered MessageGroupId was {Py.Repr(system.GetValueOrDefault("MessageGroupId"))}, expected 'grp-a'");
        Ensure(system.GetValueOrDefault("MessageDeduplicationId") == "dup-a",
            $"delivered MessageDeduplicationId was {Py.Repr(system.GetValueOrDefault("MessageDeduplicationId"))}");
        var sequence = system.GetValueOrDefault("SequenceNumber") ?? "";
        Ensure(sequence.Length > 0 && sequence.All(char.IsAsciiDigit),
            $"the queue's SequenceNumber is not numeric: {Py.Repr(system.GetValueOrDefault("SequenceNumber"))}");
        var envelope = JsonNode.Parse(msg.Body)!;
        Ensure(((string?)envelope["Message"], (string?)envelope["MessageId"]) == ("carry-ids", sent.MessageId),
            $"the envelope carried {Py.Repr(((string?)envelope["Message"], (string?)envelope["MessageId"] == sent.MessageId))}");
    }

    /// <summary>The first message long-polled from <paramref name="url"/> with every system attribute.</summary>
    private static async Task<Message> FirstMessage(FidelityContext ctx, string url, double limitS = 90.0)
    {
        var stop = FidelityTime.StartNew();
        while (stop.Elapsed < TimeSpan.FromSeconds(limitS))
        {
            var batch = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            if (batch.Count > 0)
            {
                return batch[0];
            }
        }

        throw Fail($"the subscribed FIFO queue received nothing in {limitS}s");
    }
}
