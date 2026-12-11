// Translated from behavioral/sqs/check_receive_without_wait_time_short_polls_on_a_default_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.Runtime;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-without-wait-time-short-polls-on-a-default-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveWithoutWaitTimeShortPollsOnADefaultQueue
{
    private const string Check = "receive-without-wait-time-short-polls-on-a-default-queue";

    /// <summary>
    /// A default queue reports ReceiveMessageWaitTimeSeconds 0, so a ReceiveMessage omitting
    /// WaitTimeSeconds short-polls: it answers an empty queue while a 20 s long poll opened before
    /// it still waits, and the same omitted form still receives a sent message.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-without-wait-time-short-polls-on-a-default-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-shortpoll-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        // The context hands out one client per region, so the poller is the same client: the
        // before-send hook (the SDK's BeforeRequestEvent) fires only for the 20 s long poll.
        var poller = ctx.Sqs;
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        poller.BeforeRequestEvent += (_, e) =>
        {
            if (e is WebServiceRequestEventArgs { Request: ReceiveMessageRequest { WaitTimeSeconds: 20 } })
            {
                dispatched.TrySetResult();
            }
        };

        // The explicit 20 s long poll is on the wire before the attribute read starts, and the
        // omitted-WaitTimeSeconds call follows that read's answer; nothing is sent until it has
        // answered. Had that call long-polled, the earlier long poll would have ended before it.
        var held = FidelityTime.Run(() => poller.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20,
        }));
        var left = ctx.TimeLeftSeconds;
        var sendCap = Math.Max(1.0, Math.Min(15.0, left - 15.0));
        Ensure(await FidelityTime.WaitAsync(dispatched.Task, TimeSpan.FromSeconds(sendCap)), "the WaitTimeSeconds=20 long poll was never sent");
        var waitAttr = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ReceiveMessageWaitTimeSeconds"],
        })).Attributes.GetValueOrDefault("ReceiveMessageWaitTimeSeconds");
        var first = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1 });
        var stillOpen = !held.IsCompleted;
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "long-poll-wake" });
        Ensure(await FidelityTime.WaitAsync(held, TimeSpan.FromSeconds(40)), "the open long poll did not answer within 40s");
        var woken = (await held).Messages ?? [];

        Ensure(waitAttr == "0", $"a default queue's ReceiveMessageWaitTimeSeconds was '{waitAttr}'");
        Ensure(first.Messages is null or { Count: 0 },
            $"an empty queue returned messages to a short poll: [{string.Join(", ", (first.Messages ?? []).Select(m => m.Body))}]");
        Ensure(stillOpen,
            "ReceiveMessage without WaitTimeSeconds answered only after a WaitTimeSeconds=20 long poll " +
            "opened before it on the same empty queue had ended");
        Ensure(woken.Select(m => m.Body).SequenceEqual(["long-poll-wake"]),
            $"the open long poll returned bodies [{string.Join(", ", woken.Select(m => m.Body))}] after the send");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = woken[0].ReceiptHandle });

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "short-poll-control" });

        // A short poll samples a subset of servers, so a lone message can take several polls to surface.
        left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(120.0, left - 15.0)));
        List<Message> got;
        while (true)
        {
            got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1 })).Messages ?? [];
            if (got.Count > 0)
            {
                break;
            }

            if (deadline.Elapsed > limit)
            {
                throw Fail("repeated short polls never returned the sent message");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(got.Select(m => m.Body).SequenceEqual(["short-poll-control"]),
            $"short poll returned bodies [{string.Join(", ", got.Select(m => m.Body))}]");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = got[0].ReceiptHandle });
    }
}
