using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The run queue a check's code runs from, one step at a time, and the one place its virtual clock
/// moves: once nothing is queued and nothing of the check's is running anywhere else, the loop moves
/// the clock to the next timer due, and the timers' callbacks join the queue.
/// </summary>
/// <remarks>
/// <para>
/// The loop is no thread of its own: a thread-pool work item drains the queue and ends once the
/// check is waiting on time or on something outside it; posting work, or the last outside thread
/// leaving the check, starts the next one. Only one drains at a time.
/// </para>
/// <para>
/// A drain runs with no <see cref="SynchronizationContext"/>, so an <c>await</c> of a task the loop
/// completes resumes inline, on the loop, whether or not it was <c>ConfigureAwait(false)</c> (a
/// custom context would send those to the thread pool instead). Everything the check waits on
/// completes on the loop (timers, the latency of each request), so its code stays there. What
/// completes elsewhere (a <c>Task.Run</c>, a completion source that resumes its awaiters
/// asynchronously) takes the check's code off the loop: an <em>escape</em>. The loop doesn't step
/// while any thread outside it runs the check's code, and the census records where each escape
/// resumed.
/// </para>
/// </remarks>
internal sealed class CheckLoop : SynchronizationContext
{
    [ThreadStatic]
    private static CheckLoop? t_draining;

    private readonly Lock _gate = new();
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _ready = new();
    private readonly Func<bool> _advance;
    private readonly Action<string> _deadlocked;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Census _census;
    private Thread? _owner;
    private int _foreign;
    private bool _scheduled;
    private bool _stopping;
    private bool _done;
    private long _idleSince;
    private int _idleEpoch;
    private Timer? _watchdog;

    /// <param name="advance">Moves the clock to the next timer due; <see langword="false"/> when none is scheduled.</param>
    /// <param name="deadlocked">Called (on a timer thread) when the check is stuck: nothing runs and nothing is due.</param>
    public CheckLoop(Func<bool> advance, Action<string> deadlocked, string check)
    {
        _advance = advance;
        _deadlocked = deadlocked;
        _owner = Thread.CurrentThread;
        _census = new Census(check);
    }

    /// <summary>
    /// How long the check may sit with nothing running and nothing due before it is declared stuck.
    /// Only escaped work, still queued somewhere, could wake it after that.
    /// </summary>
    public static TimeSpan DeadlockGrace { get; } = TimeSpan.FromSeconds(2);

    /// <summary>Completes once the loop has stopped and drained.</summary>
    public Task Stopped => _stopped.Task;

    /// <summary>Whether this thread is draining the loop.</summary>
    public bool IsDraining => t_draining == this;

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_gate)
        {
            if (_done)
            {
                // The check is over: whatever still arrives runs where it can.
                ThreadPool.UnsafeQueueUserWorkItem(static s => s.d(s.state), (d, state), preferLocal: false);
                return;
            }

            _ready.Enqueue((d, state));
            ScheduleLocked();
        }
    }

    public override void Send(SendOrPostCallback d, object? state) =>
        throw new NotSupportedException("A check's loop runs nothing synchronously for another thread.");

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>An awaitable that continues on the loop.</summary>
    public LoopAwaitable Yield() => new(this);

    /// <summary>A thread starts running the check's code (its execution context now carries the check).</summary>
    public void Entered()
    {
        if (IsDraining)
        {
            return;
        }

        var current = Thread.CurrentThread;
        bool escape;
        lock (_gate)
        {
            _foreign++;
            escape = !_stopping && current != _owner;
        }

        if (escape)
        {
            _census.Escape();
        }
    }

    /// <summary>A thread stops running the check's code.</summary>
    public void Left()
    {
        if (IsDraining)
        {
            return;
        }

        lock (_gate)
        {
            if (Thread.CurrentThread == _owner)
            {
                // The test's own thread ran the check up to its first wait; from now on any other
                // thread running it has escaped the loop.
                _owner = null;
            }

            if (--_foreign == 0)
            {
                ScheduleLocked();
            }
        }
    }

    /// <summary>Starts draining.</summary>
    public void Start()
    {
        lock (_gate)
        {
            ScheduleLocked();
        }
    }

    /// <summary>Stops the loop once it has run what is queued.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopping = true;
            _watchdog?.Dispose();
            ScheduleLocked(force: true);
        }
    }

    public void WriteCensus(string? failure) => _census.Write(failure);

    /// <summary>How often the check's code ran off the loop, and where it resumed; <see langword="null"/> when it never did.</summary>
    public string? Escapes() => _census.Summary();

    /// <summary>The check's code calls into its context: off the loop, that is escaped code, and the stack says whose.</summary>
    public void NoteCaller()
    {
        if (!IsDraining && _owner != Thread.CurrentThread && !_stopping)
        {
            _census.OffLoopCall();
        }
    }

    private void ScheduleLocked(bool force = false)
    {
        if (_scheduled || _done || (!force && _foreign > 0))
        {
            return;
        }

        _scheduled = true;
        if (_idleSince != 0)
        {
            _census.RealWait(Stopwatch.GetElapsedTime(_idleSince));
            _idleSince = 0;
        }

        _idleEpoch++;
        ThreadPool.UnsafeQueueUserWorkItem(static loop => loop.Drain(), this, preferLocal: false);
    }

    private void Drain()
    {
        t_draining = this;
        try
        {
            while (true)
            {
                SendOrPostCallback? callback = null;
                object? state = null;
                lock (_gate)
                {
                    if (_foreign > 0 && !_stopping)
                    {
                        // Escaped code is running: the loop waits for it to come back.
                        _scheduled = false;
                        _idleSince = Stopwatch.GetTimestamp();
                        return;
                    }

                    if (_ready.TryDequeue(out var item))
                    {
                        (callback, state) = item;
                    }
                    else if (_stopping)
                    {
                        _done = true;
                        _scheduled = false;
                        break;
                    }
                }

                if (callback is not null)
                {
                    try
                    {
                        callback(state);
                    }
#pragma warning disable CA1031 // A timer callback's exception would end a real timer's process; here it is recorded.
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        _census.Unhandled(ex);
                    }

                    continue;
                }

                if (_advance())
                {
                    _census.Advances++;
                    continue;
                }

                lock (_gate)
                {
                    if (_ready.Count > 0 || _foreign > 0)
                    {
                        continue;
                    }

                    // Nothing can run and nothing is due: the check waits on something outside the
                    // loop, which only escaped work could bring.
                    _scheduled = false;
                    _idleSince = Stopwatch.GetTimestamp();
                    var epoch = _idleEpoch;
                    _watchdog?.Dispose();
                    _watchdog = new Timer(
                        static s =>
                        {
                            var (loop, e) = ((CheckLoop, int))s!;
                            loop.Watch(e);
                        },
                        (this, epoch),
                        DeadlockGrace,
                        Timeout.InfiniteTimeSpan);
                    return;
                }
            }
        }
        finally
        {
            t_draining = null;
        }

        _watchdog?.Dispose();
        _stopped.TrySetResult();
    }

    private void Watch(int epoch)
    {
        lock (_gate)
        {
            if (epoch != _idleEpoch || _scheduled || _stopping || _foreign > 0)
            {
                return;
            }
        }

        _census.Deadlocks++;
        _deadlocked($"nothing of the check's ran and nothing was due for {DeadlockGrace.TotalSeconds:0}s of real time");
    }

    public readonly struct LoopAwaitable(CheckLoop loop) : System.Runtime.CompilerServices.ICriticalNotifyCompletion
    {
        public LoopAwaitable GetAwaiter() => this;

        public bool IsCompleted => false;

        public void GetResult()
        {
        }

        public void OnCompleted(Action continuation) => loop.Post(static s => ((Action)s!)(), continuation);

        public void UnsafeOnCompleted(Action continuation) => OnCompleted(continuation);
    }

    /// <summary>What the spike measures of each check: where it escaped the loop, and how long it waited in real time.</summary>
    private sealed class Census(string check)
    {
        private static readonly string? Path = Environment.GetEnvironmentVariable("FIDELITY_CENSUS");
        private static readonly Lock FileGate = new();
        private static readonly PropertyInfo? InternalCurrentTask =
            typeof(Task).GetProperty("InternalCurrent", BindingFlags.NonPublic | BindingFlags.Static);

        private readonly Dictionary<string, int> _escapes = new(StringComparer.Ordinal);
        private readonly List<string> _unhandled = [];
        private int _escapeCount;
        private long _realWaitTicks;
        private int _realWaits;
        public int Advances;
        public int Deadlocks;

        public void Escape()
        {
            var site = _escapeCount < 50 ? Describe() : "(not described)";
            lock (_escapes)
            {
                _escapeCount++;
                _escapes[site] = _escapes.GetValueOrDefault(site) + 1;
            }
        }

        private readonly Dictionary<string, int> _offLoop = new(StringComparer.Ordinal);

        public void OffLoopCall()
        {
            var frames = new StackTrace(2, false).GetFrames()
                .Select(f => f.GetMethod())
                .Where(m => m?.DeclaringType is { } t && !(t.Namespace ?? "").StartsWith("System", StringComparison.Ordinal))
                .Select(m => Name(m!))
                .ToList();
            var port = frames.FirstOrDefault(f => !f.StartsWith("FidelityContext", StringComparison.Ordinal) && !f.StartsWith("CheckLoop", StringComparison.Ordinal)
                && !f.StartsWith("Amazon", StringComparison.Ordinal) && !f.StartsWith("FidelityTime", StringComparison.Ordinal)) ?? "?";
            var key = "resumed " + (frames.Count > 0 ? frames[^1] : "?") + " | calling from " + port;
            lock (_escapes)
            {
                _offLoop[key] = _offLoop.GetValueOrDefault(key) + 1;
            }
        }

        private static string Name(MethodBase method)
        {
            var type = method.DeclaringType!;
            if (method.Name == "MoveNext" && type.Name.StartsWith('<') && type.DeclaringType is { } owner)
            {
                return owner.Name + "." + type.Name[1..type.Name.IndexOf('>', StringComparison.Ordinal)];
            }

            return (type.Namespace?.StartsWith("Amazon", StringComparison.Ordinal) == true ? "Amazon:" : "") + type.Name + "." + method.Name;
        }

        public string? Summary()
        {
            lock (_escapes)
            {
                if (_escapeCount == 0)
                {
                    return null;
                }

                var where = _offLoop.Count > 0 ? _offLoop : _escapes;
                return $"{_escapeCount} time(s); " + string.Join("; ", where.Select(e => $"{e.Value}x {e.Key}"));
            }
        }

        public void RealWait(TimeSpan waited)
        {
            Interlocked.Increment(ref _realWaits);
            Interlocked.Add(ref _realWaitTicks, waited.Ticks);
        }

        public void Unhandled(Exception ex)
        {
            lock (_unhandled)
            {
                _unhandled.Add(ex.GetType().Name + ": " + ex.Message);
            }
        }

        public void Write(string? failure)
        {
            if (Path is null)
            {
                return;
            }

            string line;
            lock (_escapes)
            {
                line = JsonSerializer.Serialize(new
                {
                    check,
                    escapes = _escapeCount,
                    sites = _escapes,
                    offLoop = _offLoop,
                    realWaits = _realWaits,
                    realWaitMs = TimeSpan.FromTicks(Interlocked.Read(ref _realWaitTicks)).TotalMilliseconds,
                    advances = Advances,
                    deadlocks = Deadlocks,
                    unhandled = _unhandled,
                    failure,
                });
            }

            lock (FileGate)
            {
                File.AppendAllText(Path, line + "\n");
            }
        }

        /// <summary>
        /// The code that resumed off the loop. The change of context comes before it runs, so the
        /// stack shows only what is about to run it: an async method's state machine box, or a task.
        /// </summary>
        private static string Describe()
        {
            var frames = new StackTrace(2, false).GetFrames();
            foreach (var frame in frames)
            {
                var type = frame.GetMethod()?.DeclaringType;
                if (type is { IsGenericType: true } && type.Name.StartsWith("AsyncStateMachineBox", StringComparison.Ordinal))
                {
                    return "resumed a state machine, run by " + string.Join(" < ", frames.SkipWhile(f => f.GetMethod()?.DeclaringType != type).Skip(1).Take(5).Select(f => f.GetMethod() is { } m ? m.DeclaringType?.Name + "." + m.Name : "?"));
                }
            }

            if (InternalCurrentTask?.GetValue(null) is Task task
                && typeof(Task).GetField("m_action", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(task) is Delegate action)
            {
                return "task " + action.Method.DeclaringType?.FullName + "." + action.Method.Name;
            }

            return "stack " + string.Join(" < ", frames.Take(8).Select(f => f.GetMethod() is { } m ? m.DeclaringType?.Name + "." + m.Name : "?"));
        }
    }
}
