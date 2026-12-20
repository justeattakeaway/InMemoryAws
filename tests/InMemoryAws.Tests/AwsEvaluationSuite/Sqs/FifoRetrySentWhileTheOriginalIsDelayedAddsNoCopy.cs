// Translated from behavioral/sqs/check_fifo_retry_sent_while_the_original_is_delayed_adds_no_copy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-retry-sent-while-the-original-is-delayed-adds-no-copy</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoRetrySentWhileTheOriginalIsDelayedAddsNoCopy
{
    private const string Check = "fifo-retry-sent-while-the-original-is-delayed-adds-no-copy";
    private const int QueueDelayS = 10;
    private const string NoQueue = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// On a FIFO delay queue, a retry under the original's deduplication id while the original is
    /// still delayed adds no copy; a fresh id sent at the same moment is delivered behind the original.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-retry-sent-while-the-original-is-delayed-adds-no-copy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifo-delay-dedup-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["DelaySeconds"] = $"{QueueDelayS}", ["VisibilityTimeout"] = "60" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), NoQueue));

        const string group = "orders";
        const string heldId = "held-order-1";
        var original = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "original-body", MessageGroupId = group, MessageDeduplicationId = heldId });
        var retry = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "retry-body", MessageGroupId = group, MessageDeduplicationId = heldId });
        var control = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "control-body", MessageGroupId = group, MessageDeduplicationId = $"{heldId}-fresh" });
        Ensure(retry.MessageId == original.MessageId, "the retry under a live deduplication id was answered with a new MessageId, not the original's");
        Ensure(control.MessageId != original.MessageId, "a send under a fresh deduplication id was answered with the original's MessageId");

        var start = FidelityTime.StartNew();
        List<Message> delivered = [];
        while (delivered.Count < 2)
        {
            Ensure(start.Elapsed < TimeSpan.FromSeconds(120),
                $"only {SqsFidelity.Repr(delivered.Select(m => m.Body))} arrived within 120s; expected the original and the fresh-id control");
            delivered.AddRange(await Consume(sqs, url, waitS: 20));
        }

        var latency = start.Elapsed.TotalSeconds;
        var bodies = delivered.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["original-body", "control-body"]),
            $"after the delay the group delivered {SqsFidelity.Repr(bodies)}; expected the original then the control");
        Ensure(delivered[0].MessageId == original.MessageId, "the first delivered message is not the one the original send created");
        Ensure(delivered[0].Attributes["MessageDeduplicationId"] == heldId,
            $"the original carries deduplication id '{delivered[0].Attributes["MessageDeduplicationId"]}'");

        // Hold for three times the control's own delivery latency: a copy of the retry, had one been
        // queued at the same moment, would be visible by then.
        List<Message> late = [];
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            late.AddRange(await Consume(sqs, url, waitS: 2));
        }

        Ensure(late.Count == 0, $"{late.Count} more message(s) arrived: {SqsFidelity.Repr(late.Select(m => m.Body))}");

        // The queue counters are approximate and settle shortly after the deletes.
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible", "ApproximateNumberOfMessagesDelayed"];
        var settle = FidelityTime.StartNew();
        while (true)
        {
            var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
            if (counts.Values.All(v => v == "0"))
            {
                break;
            }

            Ensure(settle.Elapsed < TimeSpan.FromSeconds(90),
                $"the drained queue still reports {{{string.Join(", ", counts.Select(kv => $"'{kv.Key}': '{kv.Value}'"))}}} after 90s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>One receive; every message it returns is deleted so the group lock releases.</summary>
    private static async Task<List<Message>> Consume(AmazonSQSClient sqs, string url, int waitS)
    {
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = waitS, MessageSystemAttributeNames = ["MessageDeduplicationId"],
        })).Messages ?? [];
        foreach (var m in got)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return got;
    }
}
