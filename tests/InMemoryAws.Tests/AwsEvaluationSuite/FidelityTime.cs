namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Waits and measurements on the running check's virtual clock, in place of <c>Task.Delay</c>,
/// <c>Stopwatch</c> and <c>DateTimeOffset.UtcNow</c>. Each reads the <see cref="FidelityContext"/>
/// created on the current async flow, so helpers can use it without being handed the context.
/// </summary>
public static class FidelityTime
{
    /// <summary>A stopwatch on virtual time, started now: <c>Stopwatch.StartNew()</c>.</summary>
    public static FidelityStopwatch StartNew() => new(FidelityContext.Current.Time);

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
    public static Task<bool> WaitAsync(Task task, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(task);
        return FidelityContext.Current.WaitForTaskAsync(task, timeout);
    }

    /// <summary>
    /// <c>Task.Run</c> for a check's concurrent workers (Python's threads). Async workers run on the
    /// check's deterministic FIFO scheduler; synchronous workers run on the thread pool while
    /// holding the virtual clock. Without a token of its own, a worker not started yet is cancelled
    /// with the check.
    /// </summary>
    public static Task Run(Action action, CancellationToken cancellationToken = default) =>
        FidelityContext.Current.RunSyncWorker(action, cancellationToken);

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task<TResult> Run<TResult>(Func<TResult> function, CancellationToken cancellationToken = default) =>
        FidelityContext.Current.RunSyncWorker(function, cancellationToken);

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task Run(Func<Task?> function, CancellationToken cancellationToken = default) =>
        FidelityContext.Current.RunAsyncWorker(function, cancellationToken);

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task<TResult> Run<TResult>(Func<Task<TResult>?> function, CancellationToken cancellationToken = default) =>
        FidelityContext.Current.RunAsyncWorker(function, cancellationToken);

    /// <summary>The virtual wall clock: <c>DateTimeOffset.UtcNow</c>.</summary>
    public static DateTimeOffset UtcNow => FidelityContext.Current.Time.GetUtcNow();

    /// <summary><c>time.monotonic()</c>: virtual seconds from an arbitrary start, for deadlines.</summary>
    public static double Monotonic()
    {
        var time = FidelityContext.Current.Time;
        return time.GetTimestamp() / (double)time.TimestampFrequency;
    }

    /// <summary><c>time.time()</c>: the virtual wall clock in seconds since the epoch.</summary>
    public static double EpochSeconds() => (UtcNow - DateTimeOffset.UnixEpoch).TotalSeconds;
}

/// <summary>Elapsed virtual time since it was created: the part of <c>Stopwatch</c> the checks use.</summary>
public sealed class FidelityStopwatch(TimeProvider time)
{
    private readonly long _start = time.GetTimestamp();

    public TimeSpan Elapsed => time.GetElapsedTime(_start);
}
