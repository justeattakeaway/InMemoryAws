using System.Diagnostics;
using Amazon.Runtime;
using Amazon.SQS.Model;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Guards the deterministic virtual-time scheduling guarantees of <see cref="FidelityContext"/>
/// and the event-driven synchronization hooks on <see cref="InMemoryAwsCloud"/>.
/// </summary>
public sealed class FidelityContextDeterminismTests
{
    [Test]
    [Timeout(30_000)]
    public async Task Disposing_WithNoCleanupsAfterVirtualDelay_RestoresSyncContext(CancellationToken cancellationToken)
    {
        var originalSyncContext = SynchronizationContext.Current;
        var ctx = new FidelityContext(cancellationToken: cancellationToken);
        await FidelityTime.Delay(TimeSpan.FromMinutes(10), cancellationToken);
        await ctx.DisposeAsync();

        SynchronizationContext.Current.ShouldBe(originalSyncContext);
    }

    [Test]
    [Timeout(30_000)]
    public async Task VirtualTime_AdvancesImmediatelyUnderHeavyThreadPoolLoad(CancellationToken cancellationToken)
    {
        using var stopNoise = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var noiseTasks = Enumerable.Range(0, Environment.ProcessorCount * 2)
            .Select(_ => Task.Run(async () =>
            {
                while (!stopNoise.IsCancellationRequested)
                {
                    await Task.Yield();
                }
            }, CancellationToken.None))
            .ToArray();

        try
        {
            var wallClock = Stopwatch.StartNew();
            await using var ctx = new FidelityContext(cancellationToken: cancellationToken);
            var virtualClock = FidelityTime.StartNew();

            for (var i = 0; i < 20; i++)
            {
                await FidelityTime.Delay(TimeSpan.FromMinutes(1), cancellationToken);
            }

            virtualClock.Elapsed.ShouldBe(TimeSpan.FromMinutes(20));
            wallClock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await stopNoise.CancelAsync();
            await Task.WhenAll(noiseTasks);
        }
    }

    [Test]
    [Timeout(30_000)]
    public async Task LongPollWakeup_IsDeterministicAcrossRepeatedRuns(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(cancellationToken: cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(FidelityContext.UniqueName(), cancellationToken)).QueueUrl;

        for (var i = 0; i < 25; i++)
        {
            var requestDispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RequestEventHandler handler = (_, e) =>
            {
                if (e is WebServiceRequestEventArgs { Request: ReceiveMessageRequest })
                {
                    requestDispatched.TrySetResult();
                }
            };
            sqs.BeforeRequestEvent += handler;
            try
            {
                var longPoll = FidelityTime.Run(async () =>
                {
                    var sw = FidelityTime.StartNew();
                    var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
                    {
                        QueueUrl = url,
                        MaxNumberOfMessages = 1,
                        WaitTimeSeconds = 18,
                    }, cancellationToken);
                    return (sw.Elapsed, resp.Messages ?? []);
                }, cancellationToken);

                var signalled = await FidelityTime.WaitAsync(requestDispatched.Task, TimeSpan.FromSeconds(5));
                signalled.ShouldBeTrue();

                await sqs.SendMessageAsync(new SendMessageRequest
                {
                    QueueUrl = url,
                    MessageBody = $"msg-{i}",
                }, cancellationToken);

                var (elapsed, messages) = await longPoll;
                messages.Count.ShouldBe(1);
                messages[0].Body.ShouldBe($"msg-{i}");
                elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(18));

                await sqs.DeleteMessageAsync(url, messages[0].ReceiptHandle, cancellationToken);
            }
            finally
            {
                sqs.BeforeRequestEvent -= handler;
            }
        }
    }

    [Test]
    [Timeout(30_000)]
    public async Task CloudSyncHooks_CompleteDeterministicallyAndHonorCancellation(CancellationToken cancellationToken)
    {
        var time = new FakeTimeProvider();
        var cloud = new InMemoryAwsCloud { TimeProvider = time };
        using var sqs = cloud.CreateSqsClient();
        var url = (await sqs.CreateQueueAsync("sync-hook-queue", cancellationToken)).QueueUrl;

        var waitTask = cloud.WaitForWaitingReceivesAsync(1, cancellationToken);
        waitTask.IsCompleted.ShouldBeFalse();

        var receiveTask = sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url,
            WaitTimeSeconds = 10,
        }, cancellationToken);

        await waitTask;
        cloud.WaitingReceiveCount.ShouldBe(1);

        // Waiting for a second receive honors cancellation promptly.
        using var cancelSecond = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var waitForTwo = cloud.WaitForWaitingReceivesAsync(2, cancelSecond.Token);
        await cancelSecond.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(waitForTwo);

        // Advancing FakeTimeProvider ends the long poll cleanly.
        time.Advance(TimeSpan.FromSeconds(10));
        var response = await receiveTask;
        (response.Messages ?? []).ShouldBeEmpty();
        cloud.WaitingReceiveCount.ShouldBe(0);

        // Background work idle hook completes when tracked work finishes.
        var releaseBackground = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cloud.TrackBackgroundWork(() => releaseBackground.Task);
        cloud.ActiveBackgroundWorkCount.ShouldBe(1);

        var idleTask = cloud.WaitForBackgroundWorkIdleAsync(cancellationToken);
        idleTask.IsCompleted.ShouldBeFalse();

        releaseBackground.SetResult();
        await idleTask;
        cloud.ActiveBackgroundWorkCount.ShouldBe(0);
    }
}
