// Translated from behavioral/sqs/check_fifo_mid_batch_delete_keeps_group_held_then_releases_the_rest_in_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-mid-batch-delete-keeps-group-held-then-releases-the-rest-in-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoMidBatchDeleteKeepsGroupHeldThenReleasesTheRestInOrder
{
    private const string Check = "fifo-mid-batch-delete-keeps-group-held-then-releases-the-rest-in-order";
    private static readonly string[] Sent = ["step-a", "step-b", "step-c", "step-d", "step-e"];

    /// <summary>
    /// Deleting one message out of an in-flight FIFO batch keeps its group held for the rest;
    /// releasing them redelivers the batch's survivors, then the unreceived tail, in send order.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-mid-batch-delete-keeps-group-held-then-releases-the-rest-in-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-fifohold-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        for (var index = 0; index < Sent.Length; index++)
        {
            await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = Sent[index], MessageGroupId = "orders", MessageDeduplicationId = $"dedup-{index}",
            });
        }

        // At most three, so at least two messages stay visible behind the held group.
        var batch = await Receive(sqs, url, 3, 10);
        var bodies = batch.Select(m => m.Body).ToList();
        Ensure(bodies.Count >= 2 && bodies.SequenceEqual(Sent[..bodies.Count]),
            $"first receive returned [{string.Join(", ", bodies)}]; expected a send-order prefix of at least two");

        var dropped = batch[1];
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = dropped.ReceiptHandle });
        var held = await Receive(sqs, url, 10, 5);
        Ensure(held.Count == 0,
            $"with {batch.Count - 1} message(s) still in flight the group yielded " +
            $"[{string.Join(", ", held.Select(m => m.Body))}]");

        var survivors = batch.Where(m => !ReferenceEquals(m, dropped)).ToList();
        foreach (var msg in survivors)
        {
            await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
            {
                QueueUrl = url, ReceiptHandle = msg.ReceiptHandle, VisibilityTimeout = 0,
            });
        }

        List<string> order = [];
        var counts = new Dictionary<string, string>();
        for (var i = 0; i < 15; i++)
        {
            var page = await Receive(sqs, url, 10, 2);
            foreach (var msg in page)
            {
                order.Add(msg.Body);
                counts[msg.Body] = msg.Attributes["ApproximateReceiveCount"];
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }

            if (order.Count >= Sent.Length - 1 && page.Count == 0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var expected = Sent.Where(b => b != dropped.Body).ToList();
        Ensure(order.SequenceEqual(expected),
            $"after the release the group delivered [{string.Join(", ", order)}]; expected [{string.Join(", ", expected)}] with the deleted " +
            $"'{dropped.Body}' never returned");
        var released = survivors.Select(m => m.Body).ToHashSet();
        var wantCounts = expected.ToDictionary(b => b, b => released.Contains(b) ? "2" : "1");
        Ensure(counts.Count == wantCounts.Count && wantCounts.All(kv => counts.GetValueOrDefault(kv.Key) == kv.Value),
            $"receive counts were {{{string.Join(", ", counts)}}}; expected {{{string.Join(", ", wantCounts)}}} (released messages twice)");
    }

    private static async Task<List<Message>> Receive(AmazonSQSClient sqs, string url, int most, int wait) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = most, WaitTimeSeconds = wait,
            VisibilityTimeout = 120,
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        })).Messages ?? [];

    /// <summary>A cleanup running <paramref name="undo"/>; only the resource's own not-found codes are swallowed.</summary>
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
