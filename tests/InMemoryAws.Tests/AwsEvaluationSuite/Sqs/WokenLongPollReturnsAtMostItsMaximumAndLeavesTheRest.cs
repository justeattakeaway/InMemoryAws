// Translated from behavioral/sqs/check_woken_long_poll_returns_at_most_its_maximum_and_leaves_the_rest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.Runtime;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.woken-long-poll-returns-at-most-its-maximum-and-leaves-the-rest</summary>
[Category("AwsEvaluationSuite")]
public sealed class WokenLongPollReturnsAtMostItsMaximumAndLeavesTheRest
{
    private const string Check = "woken-long-poll-returns-at-most-its-maximum-and-leaves-the-rest";
    private const int Max = 2;
    private static readonly string[] Sent = [.. Enumerable.Range(0, 5).Select(i => $"arrival-{i}")];

    /// <summary>
    /// A long poll still waiting on an empty queue after a short poll there has answered empty
    /// answers once a batch arrives, with at least one and never more than its MaxNumberOfMessages,
    /// and every other message of the batch stays receivable.
    /// </summary>
    [Test]
    [DisplayName("sqs.woken-long-poll-returns-at-most-its-maximum-and-leaves-the-rest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-lpmax-"),
            Attributes = new() { ["VisibilityTimeout"] = "600" },
            Tags = new() { ["sim2real"] = Check },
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

        var pending = FidelityTime.Run(() => poller.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = Max, WaitTimeSeconds = 20,
        }));
        Ensure(await FidelityTime.WaitAsync(dispatched.Task, TimeSpan.FromSeconds(Cap(ctx, 15))), "the long poll was never sent");

        // A short poll after the long poll is on the wire: the queue is still empty, and the long
        // poll has not answered, so the batch below arrives while it waits.
        var control = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = Max });
        var waiting = !pending.IsCompleted;
        var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [.. Sent.Select((b, i) => new SendMessageBatchRequestEntry { Id = $"{i}", MessageBody = b })],
        });
        Ensure((sent.Failed ?? []).Count == 0 && (sent.Successful ?? []).Count == Sent.Length,
            $"batch send: Successful={(sent.Successful ?? []).Count} Failed=[{string.Join(", ", (sent.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        Ensure(await FidelityTime.WaitAsync(pending, TimeSpan.FromSeconds(Cap(ctx, 40))), "the long poll did not answer in time");
        var woken = (await pending).Messages ?? [];

        Ensure(control.Messages is null or { Count: 0 },
            $"a short poll before any send returned messages: [{string.Join(", ", (control.Messages ?? []).Select(m => m.Body))}]");
        Ensure(waiting, "a WaitTimeSeconds=20 long poll on an empty queue had already answered before any send");
        var first = woken.Select(m => m.Body).ToList();
        Ensure(first.Count is >= 1 and <= Max,
            $"the long poll with MaxNumberOfMessages={Max} returned {first.Count} message(s): [{string.Join(", ", first)}]");
        Ensure(first.All(Sent.Contains), $"the long poll returned unknown bodies [{string.Join(", ", first)}]");

        var rest = new HashSet<string>(StringComparer.Ordinal);
        var wantRest = Sent.Except(first).ToHashSet(StringComparer.Ordinal);
        var deadline = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Cap(ctx, 60));
        while (!wantRest.IsSubsetOf(rest))
        {
            var page = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = Max, WaitTimeSeconds = 5,
            })).Messages ?? [];
            Ensure(page.Count <= Max, $"a receive capped at {Max} returned {page.Count} messages");
            rest.UnionWith(page.Select(m => m.Body));
            if (deadline.Elapsed > limit)
            {
                throw Fail(
                    $"after the long poll took [{string.Join(", ", first.Order(StringComparer.Ordinal))}], the rest were not all receivable; " +
                    $"got [{string.Join(", ", rest.Order(StringComparer.Ordinal))}], expected [{string.Join(", ", wantRest.Order(StringComparer.Ordinal))}]");
            }
        }

        var all = first.Concat(rest).ToHashSet(StringComparer.Ordinal);
        Ensure(all.SetEquals(Sent),
            $"received [{string.Join(", ", all.Order(StringComparer.Ordinal))}] in all, expected [{string.Join(", ", Sent.Order(StringComparer.Ordinal))}]");
    }

    private static double Cap(FidelityContext ctx, double capS) => Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 15.0));
}
