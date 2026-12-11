// Translated from behavioral/sqs/check_long_poll_on_held_fifo_group_returns_next_message_once_head_is_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.Runtime;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.long-poll-on-held-fifo-group-returns-next-message-once-head-is-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class LongPollOnHeldFifoGroupReturnsNextMessageOnceHeadIsDeleted
{
    private const int WaitS = 20;

    /// <summary>
    /// A long poll on a FIFO queue whose only group is held by an in-flight head does not return
    /// the group's next message early; it waits and returns that message once the head is deleted.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-short-and-long-polling.html
    /// </summary>
    [Test]
    [DisplayName("sqs.long-poll-on-held-fifo-group-returns-next-message-once-head-is-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-heldlp-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "120" },
            Tags = new() { ["sim2real"] = "held-group-long-poll" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var token = Guid.NewGuid().ToString("N")[..10];
        foreach (var step in new[] { "head", "next" })
        {
            await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"{step}-{token}", MessageGroupId = "ledger", MessageDeduplicationId = $"{step}-{token}",
            });
        }

        Message? head = null;
        var deadline = FidelityTime.StartNew();
        while (head is null)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 1 })).Messages ?? [];
            if (got.Count > 0)
            {
                head = got[0];
            }
            else if (deadline.Elapsed.TotalSeconds > 30)
            {
                throw Fail("the head message was not received within 30s");
            }
        }

        Ensure(head.Body == $"head-{token}", $"the group must yield its head first, got '{head.Body}'");

        var held = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 0 })).Messages ?? [];
        Ensure(held.Count == 0,
            $"while the head is in flight the group must yield nothing, got [{string.Join(", ", held.Select(m => m.Body))}]");

        var poller = ctx.Sqs;
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // (botocore's before-send.sqs.ReceiveMessage hook becomes the SDK's BeforeRequestEvent.)
        poller.BeforeRequestEvent += (_, e) =>
        {
            if (e is WebServiceRequestEventArgs { Request: ReceiveMessageRequest })
            {
                dispatched.TrySetResult();
            }
        };

        async Task<(TimeSpan ReturnedAt, List<Message> Msgs)> LongPoll()
        {
            var msgs = (await poller.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = WaitS })).Messages ?? [];
            return (deadline.Elapsed, msgs);
        }

        var future = FidelityTime.Run(LongPoll);
        Ensure(await FidelityTime.WaitAsync(dispatched.Task, TimeSpan.FromSeconds(Bounded(ctx, 10))), "the long poll was never dispatched");
        // fixed-wait: lets the long poll reach the queue while the group is still held.
        await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        var deletedAt = deadline.Elapsed;
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = head.ReceiptHandle });
        Ensure(await FidelityTime.WaitAsync(future, TimeSpan.FromSeconds(Bounded(ctx, WaitS + 30))), "the long poll did not return in time");
        var (returnedAt, msgs) = await future;

        var bodies = msgs.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual([$"next-{token}"]),
            "the long poll must return the group's next message once the head is deleted, " +
            $"got [{string.Join(", ", bodies)}]");
        Ensure(returnedAt >= deletedAt, "the long poll returned the next message before the held head was deleted");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msgs[0].ReceiptHandle });

        var drained = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [];
        Ensure(drained.Count == 0, $"both messages were deleted, yet the queue returned {drained.Count}");
    }

    /// <summary>A wait no longer than <paramref name="capS"/> and the runner's remaining time less a margin.</summary>
    private static double Bounded(FidelityContext ctx, double capS) =>
        Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0));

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
