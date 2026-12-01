using Amazon.SQS.Model;
using Shouldly;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// A check cancelled mid-run (its hang timeout, or the run stopped) ends at once: whatever it waits
/// on through its <see cref="FidelityContext"/> is cancelled, and the context's clock pump stops, so
/// nothing of an abandoned check keeps running.
/// </summary>
public sealed class FidelityContextCancellationTests
{
    private static readonly TimeSpan Prompt = TimeSpan.FromSeconds(5);

    [Test]
    [Timeout(30_000)]
    public async Task Cancelling_EndsAPendingDelayAndStopsThePump(CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var ctx = new FidelityContext(cancellationToken: cts.Token);

        // A worker that never returns holds the clock, so the delay can only end by cancellation.
        using var release = new ManualResetEventSlim();
        var holder = await HoldTheClock(release, cancellationToken);
        var delay = FidelityTime.Delay(TimeSpan.FromHours(1));

        await cts.CancelAsync();
        await ShouldBeCancelled(delay.WaitAsync(Prompt, cancellationToken));
        await ctx.Pump.WaitAsync(Prompt, cancellationToken);

        release.Set();
        await holder;
    }

    [Test]
    [Timeout(30_000)]
    public async Task Cancelling_EndsALongPollBlockedInTheCloud(CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var ctx = new FidelityContext(cancellationToken: cts.Token);
        var url = (await ctx.Sqs.CreateQueueAsync(FidelityContext.UniqueName(), cancellationToken)).QueueUrl;

        using var release = new ManualResetEventSlim();
        var holder = await HoldTheClock(release, cancellationToken);
        var receive = ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 20 }, cancellationToken);
        while (ctx.Cloud.WaitingReceiveCount == 0 && !receive.IsCompleted)
        {
            await Task.Delay(1, cancellationToken);
        }

        await cts.CancelAsync();
        await ShouldBeCancelled(receive.WaitAsync(Prompt, cancellationToken));
        ctx.Cloud.WaitingReceiveCount.ShouldBe(0);

        release.Set();
        await holder;
    }

    [Test]
    [Timeout(30_000)]
    public async Task Cancelling_FailsLaterWaitsRequestsAndWorkersAtOnce(CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var ctx = new FidelityContext(cancellationToken: cts.Token);
        await cts.CancelAsync();

        await ShouldBeCancelled(FidelityTime.Delay(TimeSpan.FromSeconds(1)));
        await ShouldBeCancelled(FidelityTime.WaitAsync(new TaskCompletionSource().Task, TimeSpan.FromSeconds(1)));
        await ShouldBeCancelled(ctx.Sqs.ListQueuesAsync(new ListQueuesRequest(), CancellationToken.None));

        var ran = false;
        await ShouldBeCancelled(FidelityTime.Run(() => ran = true));
        ran.ShouldBeFalse();
    }

    [Test]
    [Timeout(30_000)]
    public async Task ACancelledCheck_RetryingUntilAVirtualDeadline_StillGetsThere(CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var ctx = new FidelityContext(cancellationToken: cts.Token);
        await cts.CancelAsync();

        // A loop that swallows every failure until a deadline on the clock: each cancelled request
        // still costs its latency, so the loop ends.
        var started = FidelityTime.StartNew();
        var attempts = 0;
        while (started.Elapsed < TimeSpan.FromSeconds(1))
        {
            attempts++;
            try
            {
                await ctx.Sqs.ListQueuesAsync(new ListQueuesRequest(), CancellationToken.None);
            }
#pragma warning disable CA1031 // The loop under test swallows everything.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }

        attempts.ShouldBeGreaterThan(0);
    }

    /// <summary>
    /// Starts a worker that runs the check's code until <paramref name="release"/> is set, which holds
    /// the clock, and returns once it has started: the test cancels the check next, and a worker
    /// cancelled before it starts never starts.
    /// </summary>
    private static async Task<Task> HoldTheClock(ManualResetEventSlim release, CancellationToken cancellationToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = FidelityTime.Run(() =>
        {
            started.SetResult();
            release.Wait(cancellationToken);
        });
        await started.Task.WaitAsync(cancellationToken);
        return holder;
    }

    /// <summary>Asserts <paramref name="task"/> was cancelled, as any <see cref="OperationCanceledException"/>.</summary>
    private static async Task ShouldBeCancelled(Task task) =>
        (await Should.ThrowAsync<Exception>(task)).ShouldBeAssignableTo<OperationCanceledException>();
}
