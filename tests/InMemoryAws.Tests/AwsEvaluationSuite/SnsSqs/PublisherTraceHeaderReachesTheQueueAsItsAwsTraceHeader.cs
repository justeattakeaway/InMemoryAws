// Translated from behavioral/sns__sqs/check_publisher_trace_header_reaches_the_queue_as_its_aws_trace_header.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.publisher-trace-header-reaches-the-queue-as-its-aws-trace-header</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublisherTraceHeaderReachesTheQueueAsItsAwsTraceHeader
{
    /// <summary>
    /// A trace header sent with Publish arrives on the SQS subscriber as AWSTraceHeader with the
    /// publisher's root and sampling decision, while a publish without one carries no trace header.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.publisher-trace-header-reaches-the-queue-as-its-aws-trace-header")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var queueName = FidelityContext.UniqueName("sim2real-xsvc-trace-q-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queueName, Tags = new() { ["sim2real"] = "behavioral" } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = await QueueArn(ctx, url);

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-trace-t-"), Tags = [new() { Key = "sim2real", Value = "behavioral" }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        await AllowTopic(ctx, url, queueArn, topicArn);
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));

        var (root, header) = MintTraceHeader();

        var tracedId = (await WithTraceHeader(ctx, header,
            () => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "traced publish" }))).MessageId;
        var plainId = (await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "untraced publish" })).MessageId;

        var got = await DrainById(ctx, url, [tracedId, plainId]);

        var (tracedEnv, tracedAttrs) = got[tracedId];
        Ensure(Get(tracedEnv, "Message") == "traced publish",
            $"expected the traced delivery to carry its own body, got {Py.Repr(Get(tracedEnv, "Message"))}");
        var delivered = tracedAttrs.GetValueOrDefault("AWSTraceHeader");
        Ensure(delivered is not null,
            "expected the traced publish to reach the queue with an AWSTraceHeader system attribute, " +
            $"got attributes {Py.Repr(tracedAttrs.Keys.Order(StringComparer.Ordinal).ToList())}");
        var fields = TraceFields(delivered);
        Ensure(fields.GetValueOrDefault("Root") == root,
            $"expected AWSTraceHeader to keep the publisher's root {Py.Repr(root)}, got {Py.Repr(delivered)}");
        Ensure(fields.GetValueOrDefault("Sampled") == "0",
            $"expected AWSTraceHeader to keep the publisher's unsampled decision, got {Py.Repr(delivered)}");

        var (plainEnv, plainAttrs) = got[plainId];
        Ensure(Get(plainEnv, "Message") == "untraced publish",
            $"expected the untraced delivery to carry its own body, got {Py.Repr(Get(plainEnv, "Message"))}");
        Ensure(!plainAttrs.ContainsKey("AWSTraceHeader"),
            "expected a publish sent without a trace header to arrive without AWSTraceHeader, got " +
            $"{Py.Repr(plainAttrs.GetValueOrDefault("AWSTraceHeader"))}");
    }

    /// <summary>An unsampled X-Ray header (root, full header) whose root embeds the current epoch.</summary>
    private static (string Root, string Header) MintTraceHeader()
    {
        var root = $"1-{FidelityTime.UtcNow.ToUnixTimeSeconds():x8}-{Guid.NewGuid():N}"[..35];
        var parent = Guid.NewGuid().ToString("N")[..16];
        return (root, $"Root={root};Parent={parent};Sampled=0");
    }

    /// <summary>MessageId of the SNS envelope -> (envelope, system attributes) until every id in <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, (JsonObject Envelope, Dictionary<string, string> Attributes)>> DrainById(
        FidelityContext ctx, string url, HashSet<string> want, double budgetS = 90.0)
    {
        var sqs = ctx.Sqs;
        var got = new Dictionary<string, (JsonObject, Dictionary<string, string>)>();
        var started = FidelityTime.StartNew();
        while (!want.IsSubsetOf(got.Keys))
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["All"],
            });
            foreach (var msg in resp.Messages ?? [])
            {
                var envelope = JsonNode.Parse(msg.Body)!.AsObject();
                got[Get(envelope, "MessageId")!] = (envelope, msg.Attributes ?? []);
                await sqs.DeleteMessageAsync(url, msg.ReceiptHandle);
            }

            if (started.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"expected deliveries for {Py.Repr(want.Order(StringComparer.Ordinal).ToList())} within {budgetS:0.0}s, " +
                    $"got {Py.Repr(got.Keys.Order(StringComparer.Ordinal).ToList())}");
            }
        }

        return got;
    }
}
