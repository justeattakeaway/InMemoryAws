// Translated from behavioral/sqs/check_long_poll_on_a_locked_fifo_group_returns_the_successor_once_the_head_is_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.Runtime;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.long-poll-on-a-locked-fifo-group-returns-the-successor-once-the-head-is-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class LongPollOnALockedFifoGroupReturnsTheSuccessorOnceTheHeadIsDeleted
{
    private const string Check = "long-poll-on-a-locked-fifo-group-returns-the-successor-once-the-head-is-deleted";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// A long poll treats a FIFO message behind an in-flight group head as unavailable: it ends
    /// empty while the head is held, and a poll open when the head is deleted returns the successor.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-short-and-long-polling.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.long-poll-on-a-locked-fifo-group-returns-the-successor-once-the-head-is-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-lp-lock-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "300" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), Gone));

        string[] steps = ["step one", "step two"];
        for (var i = 0; i < steps.Length; i++)
        {
            await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = steps[i], MessageGroupId = "pipeline", MessageDeduplicationId = $"step-{i}",
            });
        }

        var head = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 5 });
        var heads = head.Messages ?? [];
        Ensure(heads.Select(m => m.Body).SequenceEqual(["step one"]),
            $"first receive returned [{string.Join(", ", heads.Select(m => m.Body))}], expected the group head only");

        var held = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(held.Count == 0,
            "a long poll while the head is in flight returned " +
            $"[{string.Join(", ", held.Select(m => m.Body))}]; the group must stay locked");

        var pollSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // (botocore's before-send.sqs.ReceiveMessage hook becomes the SDK's BeforeRequestEvent.)
        void MarkSent(object sender, RequestEventArgs e)
        {
            if (e is WebServiceRequestEventArgs { Request: ReceiveMessageRequest })
            {
                pollSent.TrySetResult();
            }
        }

        sqs.BeforeRequestEvent += MarkSent;
        ReceiveMessageResponse woken;
        {
            var waiting = FidelityTime.Run(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 20 }));
            Ensure(await FidelityTime.WaitAsync(pollSent.Task, TimeSpan.FromSeconds(15)), "the 20 s long poll was never sent");
            // fixed-wait: holds the delete until the poll has reached the queue and is waiting there
            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
            Ensure(!waiting.IsCompleted,
                "a 20 s long poll on a locked group returned after about 5 s with " +
                $"[{string.Join(", ", (waiting.IsCompletedSuccessfully ? waiting.Result.Messages ?? [] : []).Select(m => m.Body))}]; it must stay open");
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = heads[0].ReceiptHandle });
            Ensure(await FidelityTime.WaitAsync(waiting, TimeSpan.FromSeconds(60)), "the long poll did not return within 60 s");
            woken = await waiting;
        }

        sqs.BeforeRequestEvent -= MarkSent;

        var bodies = (woken.Messages ?? []).Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["step two"]),
            $"the poll open across the head's delete returned [{string.Join(", ", bodies)}], expected ['step two']");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = woken.Messages![0].ReceiptHandle });

        var after = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(after.Count == 0, $"the deleted head came back: [{string.Join(", ", after.Select(m => m.Body))}]");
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
