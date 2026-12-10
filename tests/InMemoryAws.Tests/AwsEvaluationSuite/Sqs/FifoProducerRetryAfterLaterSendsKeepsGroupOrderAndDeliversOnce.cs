// Translated from behavioral/sqs/check_fifo_producer_retry_after_later_sends_keeps_group_order_and_delivers_once.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Numerics;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-producer-retry-after-later-sends-keeps-group-order-and-delivers-once</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoProducerRetryAfterLaterSendsKeepsGroupOrderAndDeliversOnce
{
    private const string Check = "fifo-producer-retry-after-later-sends-keeps-group-order-and-delivers-once";
    private static readonly string[] GoneCodes = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];

    /// <summary>
    /// A FIFO producer that retries an acknowledged send after later sends to the same group gets
    /// the original MessageId and SequenceNumber back, and the group still delivers each message
    /// once, in first-send order.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-producer-retry-after-later-sends-keeps-group-order-and-delivers-once")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fiforetry-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), GoneCodes));

        const string group = "orders";
        var bodies = Enumerable.Range(0, 3).Select(i => $"step-{i}-{name}").ToList();
        var dedups = Enumerable.Range(0, 3).Select(i => $"op-{i}").ToList();

        Task<SendMessageResponse> Send(int i) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = bodies[i], MessageGroupId = group, MessageDeduplicationId = dedups[i],
        });

        var first = await Send(0);
        var second = await Send(1);
        var retried = await Send(0);
        var third = await Send(2);

        Ensure(retried.MessageId == first.MessageId,
            $"retry of the first send returned MessageId '{retried.MessageId}', " +
            $"expected the original '{first.MessageId}'");
        Ensure(retried.SequenceNumber == first.SequenceNumber,
            $"retry of the first send returned SequenceNumber '{retried.SequenceNumber}', " +
            $"expected the original '{first.SequenceNumber}'");
        var seqs = new[] { first, second, third }.Select(r => BigInteger.Parse(r.SequenceNumber)).ToList();
        Ensure(seqs.SequenceEqual(seqs.Order()) && seqs.Distinct().Count() == 3,
            $"sequence numbers of the three distinct sends are not strictly increasing: [{string.Join(", ", seqs)}]");

        var delivered = await ConsumeAll(sqs, url);
        Ensure(delivered.Select(m => m.Body).SequenceEqual(bodies),
            $"group delivered bodies [{string.Join(", ", delivered.Select(m => m.Body))}], expected [{string.Join(", ", bodies)}]");
        string[] wantIds = [first.MessageId, second.MessageId, third.MessageId];
        Ensure(delivered.Select(m => m.MessageId).SequenceEqual(wantIds),
            $"delivered {delivered.Count} message(s) whose ids do not match the three sends in order");
        var gotDedups = delivered.Select(m => m.Attributes["MessageDeduplicationId"]).ToList();
        Ensure(gotDedups.SequenceEqual(dedups), $"delivered dedup ids [{string.Join(", ", gotDedups)}], expected [{string.Join(", ", dedups)}]");
        var gotSeqs = delivered.Select(m => BigInteger.Parse(m.Attributes["SequenceNumber"])).ToList();
        Ensure(gotSeqs.SequenceEqual(seqs), $"delivered sequence numbers [{string.Join(", ", gotSeqs)}], expected [{string.Join(", ", seqs)}]");
    }

    /// <summary>Receive and delete until two consecutive long polls come back empty; receive order kept.</summary>
    private static async Task<List<Message>> ConsumeAll(AmazonSQSClient sqs, string url, double budgetS = 60.0)
    {
        List<Message> got = [];
        var quiet = 0;
        var deadline = FidelityTime.StartNew();
        while (quiet < 2)
        {
            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"queue kept yielding for {budgetS}s; {got.Count} message(s) so far");
            }

            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["MessageDeduplicationId", "SequenceNumber"],
            })).Messages ?? [];
            if (batch.Count == 0)
            {
                quiet++;
                continue;
            }

            quiet = 0;
            foreach (var msg in batch)
            {
                got.Add(msg);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return got;
    }

    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
}
