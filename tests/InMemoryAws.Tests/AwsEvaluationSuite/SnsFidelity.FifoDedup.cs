using System.Security.Cryptography;
using System.Text;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The FIFO deduplication checks' shared shapes (<c>sns</c>, groups <c>fifo-topic</c> and
/// <c>fifo-deduplication</c>): a FIFO topic and a FIFO queue only it may send to, both under names
/// the check chose, a subscription polled until confirmed, and <c>_collect_until</c>, everything a
/// raw queue received before a closing body.
/// </summary>
public static partial class SnsFidelity
{
    /// <summary>Python's <c>str.isdigit()</c>: not empty, and every character a digit.</summary>
    public static bool IsDigits(string? text) => !string.IsNullOrEmpty(text) && text.All(char.IsDigit);

    /// <summary><c>hashlib.sha256(text.encode("utf-8")).hexdigest()</c>.</summary>
    public static string Sha256Hex(string text) =>
#pragma warning disable CA1308 // hexdigest() is lower case.
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
#pragma warning restore CA1308

    /// <summary>A Publish answer as boto3 hands it back, less its ResponseMetadata.</summary>
    public static string PublishRepr(PublishResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var row = new Dictionary<string, object?> { ["MessageId"] = response.MessageId };
        if (response.SequenceNumber is not null)
        {
            row["SequenceNumber"] = response.SequenceNumber;
        }

        return Py.Repr(row);
    }

    /// <summary>
    /// A FIFO topic named exactly <paramref name="name"/>, tagged <c>sim2real=<paramref name="tag"/></c>,
    /// with <c>ContentBasedDeduplication</c> set to <paramref name="contentBased"/> when it is given;
    /// its DeleteTopic is registered. Returns the ARN.
    /// </summary>
    public static async Task<string> CreateNamedFifoTopic(FidelityContext ctx, string name, string tag, bool? contentBased)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var attributes = new Dictionary<string, string> { ["FifoTopic"] = "true" };
        if (contentBased is { } on)
        {
            attributes["ContentBasedDeduplication"] = on ? "true" : "false";
        }

        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = attributes, Tags = [new() { Key = "sim2real", Value = tag }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
        return arn;
    }

    /// <summary>
    /// A FIFO queue named exactly <paramref name="name"/>, tagged <c>sim2real=<paramref name="tag"/></c>,
    /// that admits SendMessage only from <paramref name="topicArn"/>; its DeleteQueue is registered.
    /// Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> CreateNamedFifoQueue(FidelityContext ctx, string name, string tag, string topicArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = tag },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = await QueueArn(ctx, url);
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    /// <summary>
    /// Subscribe the queue (<c>ReturnSubscriptionArn</c>, raw delivery for <paramref name="raw"/>),
    /// register its Unsubscribe, and read PendingConfirmation once a second until it is
    /// <c>"false"</c>; past <paramref name="timeoutS"/> seconds, fail with
    /// <c>stillPending(state)</c>. Returns the subscription ARN.
    /// </summary>
    public static async Task<string> SubscribeConfirmed(
        FidelityContext ctx, string topicArn, string queueArn, bool raw, Func<string?, string> stillPending, double timeoutS = 60.0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(stillPending);
        var sub = await Subscribe(ctx, topicArn, queueArn, raw ? new() { ["RawMessageDelivery"] = "true" } : null);
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var state = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub }))
                .Attributes?.GetValueOrDefault("PendingConfirmation");
            if (state == "false")
            {
                return sub;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(timeoutS))
            {
                throw Fail(stillPending(state));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// <c>_collect_until</c>: (body, <c>second(message)</c>) of every message a raw queue received
    /// before <paramref name="lastBody"/>, in receive order, long-polling 5 s; each is deleted once
    /// read. With <paramref name="messageAttributes"/> the receive asks for every message attribute,
    /// else for the <c>MessageDeduplicationId</c> system attribute.
    /// </summary>
    public static async Task<List<(string Body, string? Second)>> CollectUntil(
        FidelityContext ctx, string url, string lastBody, Func<Message, string?> second, bool messageAttributes = false, double budgetS = 120.0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(second);
        var sqs = ctx.Sqs;
        var got = new List<(string Body, string? Second)>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            var request = new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 };
            if (messageAttributes)
            {
                request.MessageAttributeNames = ["All"];
            }
            else
            {
                request.MessageSystemAttributeNames = ["MessageDeduplicationId"];
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(request)).Messages ?? [])
            {
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
                if (m.Body == lastBody)
                {
                    return got;
                }

                got.Add((m.Body, second(m)));
            }
        }

        throw Fail($"closing message never reached the queue in {budgetS}s; got {Py.Repr(got)}");
    }

    /// <summary>A message's <c>MessageDeduplicationId</c> system attribute, or <see langword="null"/>.</summary>
    public static string? DedupIdOf(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.Attributes?.GetValueOrDefault("MessageDeduplicationId");
    }
}
