namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Waits and measurements on the running check's virtual clock, in place of <c>Task.Delay</c>,
/// <c>Stopwatch</c> and <c>DateTimeOffset.UtcNow</c>. Each reads the <see cref="FidelityContext"/>
/// created on the current async flow, so helpers can use it without being handed the context.
/// </summary>
public static class FidelityTime
{
    /// <summary>A stopwatch on virtual time, started now: <c>Stopwatch.StartNew()</c>.</summary>
    /// <remarks>Starting one is the check at work (it is about to measure something), so the clock holds.</remarks>
    public static FidelityStopwatch StartNew()
    {
        var context = FidelityContext.Current;
        context.MarkActivity();
        return new(context.Time);
    }

    /// <summary>Waits <paramref name="delay"/> of virtual time: <c>Task.Delay(delay)</c>.</summary>
    public static Task Delay(TimeSpan delay, CancellationToken cancellationToken = default) =>
        FidelityContext.Current.Delay(delay, cancellationToken);

    /// <summary>
    /// Waits for <paramref name="task"/> to finish, for at most <paramref name="timeout"/> of virtual
    /// time: Python's <c>event.wait(timeout)</c> or <c>concurrent.futures.wait(fs, timeout)</c>.
    /// Use it in place of <c>Task.WhenAny(task, FidelityTime.Delay(timeout))</c>: that delay stays
    /// pending after the task finishes, and a pending delay keeps the clock moving under the rest of
    /// the check whenever it pauses (a busy machine), so a later measurement comes out seconds long.
    /// </summary>
    /// <returns>Whether <paramref name="task"/> finished within <paramref name="timeout"/>; it is not awaited, so its exception is not thrown.</returns>
    public static async Task<bool> WaitAsync(Task task, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(task);
        var context = FidelityContext.Current;
        using var stop = new CancellationTokenSource();
        var delay = context.Delay(timeout, stop.Token);
        var finished = await Task.WhenAny(task, delay) == task;
        if (!finished)
        {
            // A cancelled check ends the delay early: that is no timeout.
            context.CancellationToken.ThrowIfCancellationRequested();
        }

        // The check acts on the outcome at once: hold the clock for it, as when a delay ends. Cancelling
        // the delay releases its deadline before Cancel returns, so the clock stops moving for it now.
        context.MarkActivity();
#pragma warning disable CA1849 // CancelAsync would release the deadline later, on another thread.
        stop.Cancel();
#pragma warning restore CA1849
        return finished;
    }

    /// <summary>
    /// <c>Task.Run</c> for a check's concurrent workers (Python's threads). A worker counts as the
    /// check at work from the moment it is queued, so the clock can't move on before it starts: on a
    /// busy machine a queued worker may wait a while for a thread. Without a token of its own, a
    /// worker not started yet is cancelled with the check.
    /// </summary>
    public static Task Run(Action action, CancellationToken cancellationToken = default)
    {
        var context = FidelityContext.Current;
        var work = context.QueueWork();
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : context.CancellationToken;
        return Track(work, Task.Run(() => { work.Start(); action(); }, cancellationToken));
    }

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task<TResult> Run<TResult>(Func<TResult> function, CancellationToken cancellationToken = default)
    {
        var context = FidelityContext.Current;
        var work = context.QueueWork();
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : context.CancellationToken;
        return Track(work, Task.Run(() => { work.Start(); return function(); }, cancellationToken));
    }

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task Run(Func<Task?> function, CancellationToken cancellationToken = default)
    {
        var context = FidelityContext.Current;
        var work = context.QueueWork();
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : context.CancellationToken;
        return Track(work, Task.Run(() => { work.Start(); return function(); }, cancellationToken));
    }

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task<TResult> Run<TResult>(Func<Task<TResult>?> function, CancellationToken cancellationToken = default)
    {
        var context = FidelityContext.Current;
        var work = context.QueueWork();
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : context.CancellationToken;
        return Track(work, Task.Run(() => { work.Start(); return function(); }, cancellationToken));
    }

    /// <summary>A worker cancelled before it started never starts: it stops counting once its task is done.</summary>
    private static T Track<T>(FidelityContext.QueuedWork work, T task)
        where T : Task
    {
        task.ContinueWith(static (_, w) => ((FidelityContext.QueuedWork)w!).Start(), work, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    /// <summary>The virtual wall clock: <c>DateTimeOffset.UtcNow</c>.</summary>
    public static DateTimeOffset UtcNow => FidelityContext.Current.Time.GetUtcNow();
}

/// <summary>Elapsed virtual time since it was created: the part of <c>Stopwatch</c> the checks use.</summary>
public sealed class FidelityStopwatch(TimeProvider time)
{
    private readonly long _start = time.GetTimestamp();

    public TimeSpan Elapsed => time.GetElapsedTime(_start);
}
