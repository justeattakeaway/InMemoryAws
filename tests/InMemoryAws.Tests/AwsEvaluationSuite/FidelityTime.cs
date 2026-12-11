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

#pragma warning disable CA1849 // The delay's cancellation is posted to the loop either way.
        stop.Cancel();
#pragma warning restore CA1849
        return finished;
    }

    /// <summary>
    /// <c>Task.Run</c> for a check's concurrent workers (Python's threads). Each starts on the check's
    /// loop, after whatever is queued there, and the workers take turns at each request or wait.
    /// Without a token of its own, a worker not started yet is cancelled with the check.
    /// </summary>
    public static Task Run(Action action, CancellationToken cancellationToken = default) =>
        Start(() => { action(); return Task.FromResult(0); }, cancellationToken);

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task<TResult> Run<TResult>(Func<TResult> function, CancellationToken cancellationToken = default) =>
        Start(() => Task.FromResult(function()), cancellationToken);

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task Run(Func<Task?> function, CancellationToken cancellationToken = default) =>
        Start(async () =>
        {
            if (function() is { } task)
            {
                await task;
            }

            return 0;
        }, cancellationToken);

    /// <inheritdoc cref="Run(Action, CancellationToken)"/>
    public static Task<TResult> Run<TResult>(Func<Task<TResult>?> function, CancellationToken cancellationToken = default) =>
        Start(() => function() ?? Task.FromCanceled<TResult>(new CancellationToken(true)), cancellationToken);

    /// <summary>
    /// <c>ThreadPoolExecutor(max_workers=workers).map(fn, items)</c>: <paramref name="workers"/> workers
    /// take the items in turn, as the executor's threads do, and the results come back in the items'
    /// order. Every item runs even when one fails; the first failure, in the items' order, is thrown.
    /// </summary>
    public static async Task<TResult[]> Map<T, TResult>(int workers, IReadOnlyList<T> items, Func<T, Task<TResult>> fn)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(fn);
        var results = new TResult[items.Count];
        var failures = new Exception?[items.Count];
        var next = -1;
        await Task.WhenAll(Enumerable.Range(0, Math.Min(workers, items.Count)).Select(_ => Run(async () =>
        {
            int i;
            while ((i = Interlocked.Increment(ref next)) < items.Count)
            {
                try
                {
                    results[i] = await fn(items[i]);
                }
#pragma warning disable CA1031 // Rethrown below, in the items' order.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    failures[i] = ex;
                }
            }
        })));
        if (failures.FirstOrDefault(f => f is not null) is { } failure)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }

        return results;
    }

    private static Task<TResult> Start<TResult>(Func<Task<TResult>> body, CancellationToken cancellationToken)
    {
        var context = FidelityContext.Current;
        return context.StartWorker(body, cancellationToken.CanBeCanceled ? cancellationToken : context.CancellationToken);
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

/// <summary>
/// Python's <c>threading.Event</c>, for a check's workers: once set, every waiter carries on, on the
/// check's loop. Use it, not a bare <see cref="TaskCompletionSource"/>, for a signal several workers
/// wait on: of several <c>await</c>s of one task, .NET resumes all but the last on the thread pool,
/// off the loop; here each waiter awaits a task of its own.
/// </summary>
public sealed class FidelityEvent
{
    private readonly TaskCompletionSource _set = new();

    public bool IsSet => _set.Task.IsCompleted;

    public void Set() => _set.TrySetResult();

    public Task WaitAsync() =>
        _set.Task.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
