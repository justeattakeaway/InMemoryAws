// Translated from behavioral/sns/check_fifo_publish_one_byte_over_256_kib_refused_without_consuming_its_deduplication_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-publish-one-byte-over-256-kib-refused-without-consuming-its-deduplication-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoPublishOneByteOver256KibRefusedWithoutConsumingItsDeduplicationId
{
    private const int Limit = 262144;

    private const string Label = "sns-fifo-publish-size-dedup";

    /// <summary>
    /// A FIFO topic refuses a 262145-byte Publish as too long and stores nothing, so a 262144-byte
    /// Publish that reuses its group and deduplication ids is accepted and is the only body delivered.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-publish-one-byte-over-256-kib-refused-without-consuming-its-deduplication-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateNamedFifoTopic(ctx, FidelityContext.UniqueName("sim2real-fifo-size-") + ".fifo", Label, contentBased: false);
        var queueUrl = await FifoQueueSubscribed(ctx, topicArn);

        const string groupId = "size-edge";
        var dedupId = FidelityContext.UniqueName("dedup-");
        var oversize = new string('o', Limit + 1);
        var atLimit = new string('k', Limit);
        var (oversizeBytes, atLimitBytes) = (Encoding.UTF8.GetByteCount(oversize), Encoding.UTF8.GetByteCount(atLimit));
        Ensure((oversizeBytes, atLimitBytes) == (Limit + 1, Limit),
            $"body construction gave {oversizeBytes} and {atLimitBytes} bytes");

        var (code, message) = await Refusal(() => sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = oversize, MessageGroupId = groupId, MessageDeduplicationId = dedupId,
        }));
        Ensure((code, message) == ("InvalidParameter", "Invalid parameter: Message too long"),
            $"a {Limit + 1}-byte FIFO publish must be refused with InvalidParameter " +
            $"'Invalid parameter: Message too long', got {Py.Repr(code)} {Py.Repr(message)}");

        var accepted = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = atLimit, MessageGroupId = groupId, MessageDeduplicationId = dedupId,
        });
        Ensure(!string.IsNullOrEmpty(accepted.MessageId) && IsDigits(accepted.SequenceNumber ?? ""),
            $"a {Limit}-byte FIFO publish must return a MessageId and a numeric SequenceNumber, got " +
            PublishRepr(accepted));

        var started = FidelityTime.StartNew();
        var first = await WaitForMessages(ctx, queueUrl, budgetS: 120.0);
        var latency = started.Elapsed.TotalSeconds;
        var later = await CollectFor(ctx, queueUrl, Math.Max(10.0, 3 * latency));
        var delivered = first.Concat(later).ToList();
        var shapes = delivered
            .Select(m => (Encoding.UTF8.GetByteCount(m.Body), m.Body[..Math.Min(1, m.Body.Length)], m.Attributes?.GetValueOrDefault("MessageGroupId")))
            .ToList();
        Ensure(shapes.SequenceEqual(new List<(int, string, string?)> { (Limit, "k", groupId) }),
            "the queue must receive exactly the accepted 262144-byte body in its group and nothing of " +
            $"the refused one; got (bytes, first char, group) {Py.Repr(shapes)}");
        Ensure(delivered[0].Body == atLimit, "the delivered body differs from the accepted one");
    }

    /// <summary>A FIFO queue only this topic may send to, subscribed with raw delivery and confirmed.</summary>
    private static async Task<string> FifoQueueSubscribed(FidelityContext ctx, string topicArn)
    {
        var (url, queueArn) = await CreateNamedFifoQueue(ctx, FidelityContext.UniqueName("sim2real-fifo-size-q-") + ".fifo", Label, topicArn);
        await SubscribeConfirmed(ctx, topicArn, queueArn, raw: true,
            pending => $"the queue subscription stayed PendingConfirmation={Py.Repr(pending)}");
        return url;
    }

    /// <summary>One long poll; every message returned is deleted so the group's next one can follow.</summary>
    private static async Task<List<Message>> Receive(FidelityContext ctx, string url, int waitS)
    {
        var sqs = ctx.Sqs;
#pragma warning disable CS0618 // The check deliberately uses the legacy AttributeNames parameter.
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = waitS, AttributeNames = ["All"],
        })).Messages ?? [];
#pragma warning restore CS0618
        foreach (var m in msgs)
        {
            await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
        }

        return msgs;
    }

    private static async Task<List<Message>> WaitForMessages(FidelityContext ctx, string url, double budgetS)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var msgs = await Receive(ctx, url, 5);
            if (msgs.Count > 0)
            {
                return msgs;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"nothing reached the queue within {budgetS}s of the publish");
            }
        }
    }

    /// <summary>Every message the queue yields over the whole window, so a late arrival is quoted.</summary>
    private static async Task<List<Message>> CollectFor(FidelityContext ctx, string url, double windowS)
    {
        var deadline = FidelityTime.StartNew();
        var seen = new List<Message>();
        while (deadline.Elapsed < TimeSpan.FromSeconds(windowS))
        {
            seen.AddRange(await Receive(ctx, url, 2));
        }

        return seen;
    }
}
