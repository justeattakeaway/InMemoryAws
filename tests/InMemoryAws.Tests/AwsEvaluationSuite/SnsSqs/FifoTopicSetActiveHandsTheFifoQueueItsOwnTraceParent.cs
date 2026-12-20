// Translated from behavioral/sns__sqs/check_fifo_topic_set_active_hands_the_fifo_queue_its_own_trace_parent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-set-active-hands-the-fifo-queue-its-own-trace-parent</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicSetActiveHandsTheFifoQueueItsOwnTraceParent
{
    private const string Check = "fifo-topic-set-active-hands-the-fifo-queue-its-own-trace-parent";

    private static readonly Regex SegmentId = new("^[0-9a-f]{16}$");

    /// <summary>
    /// A FIFO topic set to PassThrough hands the queue the publisher's trace header unchanged.
    /// SetTopicAttributes then takes TracingConfig=Active on it, and the FIFO queue gets the
    /// publisher's root and sampling decision under a new Parent the topic minted in its place.
    /// </summary>
    /// <remarks>
    /// The Python check puts an X-Ray resource policy letting the topic write trace segments; X-Ray
    /// is not emulated and the policy is only setup (nothing reads it back), so the port leaves it out.
    /// </remarks>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-set-active-hands-the-fifo-queue-its-own-trace-parent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-trcf-t-") + ".fifo",
            Attributes = new() { ["FifoTopic"] = "true" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }), "NotFound"));

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-xsvc-trcf-q-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(queueUrl), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = await QueueArn(ctx, queueUrl);
        await AllowTopic(ctx, queueUrl, queueArn, topic);

        // The topic may write trace segments only through an X-Ray resource policy naming it
        // (xray:PutResourcePolicy): X-Ray is not emulated, so there is nothing to put.

        var sub = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topic, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topic, AttributeName = "TracingConfig", AttributeValue = "PassThrough" });
        var attrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes;
        Ensure((attrs.GetValueOrDefault("FifoTopic"), attrs.GetValueOrDefault("TracingConfig")) == ("true", "PassThrough"),
            $"the FIFO topic reads FifoTopic={Py.Repr(attrs.GetValueOrDefault("FifoTopic"))} " +
            $"TracingConfig={Py.Repr(attrs.GetValueOrDefault("TracingConfig"))} after setting PassThrough");

        var (msgId, root, parent) = await PublishTraced(ctx, topic, "through a pass-through FIFO topic");
        var passed = TraceFields(await DeliveredHeader(ctx, queueUrl, msgId));
        Ensure(passed.Count == 3 && passed.GetValueOrDefault("Root") == root && passed.GetValueOrDefault("Parent") == parent
            && passed.GetValueOrDefault("Sampled") == "1",
            $"a PassThrough FIFO topic delivered trace header {Py.Repr(passed)}; the publisher sent " +
            $"Root={root};Parent={parent};Sampled=1");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topic, AttributeName = "TracingConfig", AttributeValue = "Active" });
        attrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes;
        Ensure((attrs.GetValueOrDefault("FifoTopic"), attrs.GetValueOrDefault("TracingConfig")) == ("true", "Active"),
            $"the FIFO topic reads FifoTopic={Py.Repr(attrs.GetValueOrDefault("FifoTopic"))} " +
            $"TracingConfig={Py.Repr(attrs.GetValueOrDefault("TracingConfig"))} after setting Active");

        (msgId, root, parent) = await PublishTraced(ctx, topic, "through an actively traced FIFO topic");
        var traced = TraceFields(await DeliveredHeader(ctx, queueUrl, msgId));
        Ensure((traced.GetValueOrDefault("Root"), traced.GetValueOrDefault("Sampled")) == (root, "1"),
            $"the FIFO queue got trace header {Py.Repr(traced)}; the publisher's root was {Py.Repr(root)}");
        Ensure(traced.GetValueOrDefault("Parent") != parent,
            "an Active FIFO topic must replace the publisher's Parent with one it mints, yet the " +
            "delivered Parent is the publisher's");
        Ensure(SegmentId.IsMatch(traced.GetValueOrDefault("Parent") ?? ""),
            $"the Parent the Active FIFO topic delivered, {Py.Repr(traced.GetValueOrDefault("Parent"))}, is not 16 hex digits");
    }

    /// <summary>Publish with a fresh sampled X-Amzn-Trace-Id; returns (message id, root, parent).</summary>
    private static async Task<(string MessageId, string Root, string Parent)> PublishTraced(FidelityContext ctx, string topicArn, string body)
    {
        var root = $"1-{FidelityTime.UtcNow.ToUnixTimeSeconds():x8}-{RandomHex(12)}";
        var parent = RandomHex(8);
        var messageId = (await WithTraceHeader(ctx, $"Root={root};Parent={parent};Sampled=1", () => ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body, MessageGroupId = "traced", MessageDeduplicationId = RandomHex(8),
        }))).MessageId;
        return (messageId, root, parent);
    }

    /// <summary>The AWSTraceHeader the queue holds on the notification for <paramref name="messageId"/>.</summary>
    private static async Task<string> DeliveredHeader(FidelityContext ctx, string queueUrl, string messageId)
    {
        var sqs = ctx.Sqs;
        var budget = TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30.0)));
        var started = FidelityTime.StartNew();
        while (true)
        {
            var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["AWSTraceHeader"],
            });
            foreach (var msg in got.Messages ?? [])
            {
                await sqs.DeleteMessageAsync(queueUrl, msg.ReceiptHandle);
                if (Get(JsonNode.Parse(msg.Body)!.AsObject(), "MessageId") == messageId)
                {
                    var header = msg.Attributes?.GetValueOrDefault("AWSTraceHeader");
                    if (string.IsNullOrEmpty(header))
                    {
                        throw Fail($"the notification arrived without AWSTraceHeader: {msg.Body}");
                    }

                    return header;
                }
            }

            if (started.Elapsed > budget)
            {
                throw Fail($"notification {Py.Repr(messageId)} never reached the queue");
            }
        }
    }
}
