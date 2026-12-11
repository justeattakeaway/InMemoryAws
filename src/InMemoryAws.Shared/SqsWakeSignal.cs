namespace InMemoryAws;

/// <summary>
/// A pulse that wakes every receive waiting on it, and stays pending until a woken receive
/// consumes it, so a receive that starts waiting after a pulse it hasn't seen returns at once. The
/// waiters resume through <see cref="InMemoryAwsCloud.Defer"/>, never on the stack of whoever
/// pulsed.
/// </summary>
internal sealed class SqsWakeSignal(InMemoryAwsCloud cloud)
{
    private readonly object _gate = new();
    private TaskCompletionSource<bool>? _waiters;
    private bool _pending;

    public void Pulse()
    {
        TaskCompletionSource<bool>? wake;
        lock (_gate)
        {
            _pending = true;
            wake = _waiters;
            _waiters = null;
        }

        if (wake is not null)
        {
            cloud.Defer(() => wake.SetResult(true));
        }
    }

    /// <summary>Waits for a pulse; <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> is cancelled first.</summary>
    public Task WaitAsync(CancellationToken cancellationToken)
    {
        Task pulsed;
        lock (_gate)
        {
            if (_pending)
            {
                return Task.CompletedTask;
            }

            _waiters ??= new TaskCompletionSource<bool>();
            pulsed = _waiters.Task;
        }

        return cancellationToken.CanBeCanceled ? WaitAsync(pulsed, cancellationToken) : pulsed;
    }

    /// <summary>Clears the pending pulse, once a woken receive has looked.</summary>
    public void Consume()
    {
        lock (_gate)
        {
            _pending = false;
        }
    }

    private static async Task WaitAsync(Task pulsed, CancellationToken cancellationToken)
    {
        var cancelled = new TaskCompletionSource<bool>();
        using (cancellationToken.Register(static s => ((TaskCompletionSource<bool>)s!).TrySetResult(true), cancelled))
        {
            if (await Task.WhenAny(pulsed, cancelled.Task).ConfigureAwait(true) != pulsed)
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }
    }
}
