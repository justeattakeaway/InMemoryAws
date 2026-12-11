using Amazon.SQS.Model;
using Shouldly;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// A check cancelled mid-run (its hang timeout, or the run stopped) ends at once: whatever it waits
/// on through its <see cref="FidelityContext"/> is cancelled. Time moves only while nothing of the
/// check's runs, so cancelling from the check's own code, before it next waits, cancels the wait
/// before the clock could end it.
/// </summary>
public sealed class FidelityContextCancellationTests
{
    private static readonly TimeSpan Prompt = TimeSpan.FromSeconds(5);

    [Test]
    [Timeout(30_000)]
    public async Task Cancelling_EndsAPendingDelay(CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var ctx = new FidelityContext(cancellationToken: cts.Token);
        var start = ctx.Time.GetUtcNow();
        var delay = FidelityTime.Delay(TimeSpan.FromHours(1));

#pragma warning disable CA1849 // Cancelled here, synchronously: CancelAsync would cancel from another thread, after the clock had moved.
        cts.Cancel();
#pragma warning restore CA1849
        await ShouldBeCancelled(delay.WaitAsync(Prompt, cancellationToken));
        (ctx.Time.GetUtcNow() - start).ShouldBeLessThan(TimeSpan.FromHours(1));
    }

    [Test]
    [Timeout(30_000)]
    public async Task Disposing_StopsTheLoop(CancellationToken cancellationToken)
    {
        var ctx = new FidelityContext(cancellationToken: cancellationToken);
        await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        await ctx.DisposeAsync();
        await ctx.Loop.Stopped.WaitAsync(Prompt, cancellationToken);
    }

    [Test]
    [Timeout(30_000)]
    public async Task Cancelling_EndsALongPollBlockedInTheCloud(CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var ctx = new FidelityContext(cancellationToken: cts.Token);
        var url = (await ctx.Sqs.CreateQueueAsync(FidelityContext.UniqueName(), cancellationToken)).QueueUrl;

        var receive = ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 20 }, cancellationToken);
        while (ctx.Cloud.WaitingReceiveCount == 0 && !receive.IsCompleted)
        {
            await FidelityTime.Delay(TimeSpan.FromMilliseconds(1));
        }

#pragma warning disable CA1849 // See Cancelling_EndsAPendingDelay.
        cts.Cancel();
#pragma warning restore CA1849
        await ShouldBeCancelled(receive.WaitAsync(Prompt, cancellationToken));
        ctx.Cloud.WaitingReceiveCount.ShouldBe(0);
    }

    [Test]
    [Timeout(30_000)]
    public async Task Cancelling_FailsLaterWaitsRequestsAndWorkersAtOnce(CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var ctx = new FidelityContext(cancellationToken: cts.Token);
#pragma warning disable CA1849 // See Cancelling_EndsAPendingDelay.
        cts.Cancel();
#pragma warning restore CA1849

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
#pragma warning disable CA1849 // See Cancelling_EndsAPendingDelay.
        cts.Cancel();
#pragma warning restore CA1849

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
    /// Asserts <paramref name="task"/> was cancelled, as any <see cref="OperationCanceledException"/>.
    /// (Not Shouldly's <c>ThrowAsync</c>: it awaits on the thread pool, off the check's loop.)
    /// </summary>
    private static async Task ShouldBeCancelled(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new ShouldAssertException("expected the task to be cancelled, but it completed");
    }
}
