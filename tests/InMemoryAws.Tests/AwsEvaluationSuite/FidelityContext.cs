using System.Collections.Concurrent;
using System.Threading.Channels;
using Amazon.DynamoDBv2;
using Amazon.EventBridge;
using Amazon.IdentityManagement;
using Amazon.S3;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using InMemoryAws.Http;
using Microsoft.Extensions.Time.Testing;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The C# counterpart of the <c>ctx</c> object the AWS emulator evaluation suite's runner hands each
/// <c>check_*.py</c> (see <c>fidelity_tests_runner/context.py</c>). Each test gets its own
/// <see cref="InMemoryAwsCloud"/>, so checks run in parallel without sharing state.
/// </summary>
/// <remarks>
/// <para>
/// Clients are real <see cref="AmazonSQSClient"/>, <see cref="AmazonSimpleNotificationServiceClient"/> and
/// <see cref="AmazonEventBridgeClient"/> instances wired to the cloud through
/// <see cref="InMemoryAwsHttpMessageHandler"/>, so every call goes through the same JSON-protocol (SQS,
/// EventBridge) or Query-protocol (SNS) serialization a production SDK client would use.
/// </para>
/// <para>
/// Each check runs on virtual time: the cloud's clock is a <see cref="FakeTimeProvider"/>, and the
/// check waits and measures through <see cref="FidelityTime"/> instead of <c>Task.Delay</c> and
/// <c>Stopwatch</c>. Time stands still while the check is working and moves only while something is
/// waiting on it: a <see cref="FidelityTime.Delay"/>, or a <c>ReceiveMessage</c> blocked in a long
/// poll. Once the check is idle, a pump moves the clock straight to the next thing due: the soonest
/// pending delay, long-poll deadline or timer of the cloud's (a visibility timeout, a scheduled rule,
/// a delivery retry). A wait of five minutes takes as long as one of a second, and every wait ends
/// exactly on time. Every request also costs <see cref="RequestLatency"/>.
/// </para>
/// <para>
/// Each check runs its continuations and <see cref="FidelityTime.Run(Func{Task?}, CancellationToken)"/>
/// async workers on a dedicated single-threaded FIFO <see cref="SynchronizationContext"/>, so the
/// pump knows with certainty when the check is idle: the FIFO queue is empty, no thread is running
/// the check's code (counted via <see cref="CurrentContext"/>), no synchronous worker or tracked
/// cloud background delivery is active, and every in-flight SDK call is parked in a long poll.
/// Only then does the pump step the virtual clock straight to the next due deadline, with zero
/// real-time sleeping and no dependence on global <see cref="ThreadPool.PendingWorkItemCount"/>.
/// </para>
/// </remarks>
public sealed class FidelityContext : IAsyncDisposable
{
    /// <summary>The runner's default region (<c>DEFAULT_REGION</c> in <c>harness.py</c>).</summary>
    public const string DefaultRegion = "us-west-2";

    /// <summary>The runner's per-check budget for an ordinary check, in virtual time.</summary>
    public const int BudgetMilliseconds = 60_000;

    /// <summary>The runner's per-check budget for a <c>timing:real-time</c> check, in virtual time.</summary>
    public const int RealTimeBudgetMilliseconds = 600_000;

    /// <summary>
    /// The real-time limit on each test. A check finishes in well under a second of real time
    /// however much virtual time it waits out, so this only stops a hung check holding up the run.
    /// </summary>
    public const int HangTimeoutMilliseconds = 60_000;

    /// <summary>
    /// The virtual time each request takes, as a stand-in for the network round trip. A loop that
    /// polls with no wait (a receive that keeps finding a visible message, or with
    /// <c>WaitTimeSeconds</c> 0) would only reach its deadline after a request per millisecond, so a
    /// port waits between such polls (<see cref="FidelityTime.Delay"/>, or a long poll) where the
    /// original leans on AWS's round trip.
    /// </summary>
    public static readonly TimeSpan RequestLatency = TimeSpan.FromMilliseconds(1);

    /// <summary>
    /// The context of the check on this async flow. A thread runs the check's code exactly while its
    /// execution context carries the context, so the change handler counts those threads.
    /// </summary>
    private static readonly AsyncLocal<FidelityContext?> CurrentContext = new(OnCurrentContextChanged);

    /// <summary>The config of the context's client being constructed on this thread, for <see cref="SdkCallCustomizer"/>.</summary>
    [ThreadStatic]
    private static ClientConfig? ClientUnderConstruction;

    /// <summary>Set inside an SDK call of a context's client, whose HTTP request the call already counts.</summary>
    private static readonly AsyncLocal<bool> InSdkCall = new();

    private readonly List<Func<Task>> _cleanups = [];
    private readonly Dictionary<string, AmazonSQSClient> _clients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AmazonSimpleNotificationServiceClient> _snsClients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AmazonEventBridgeClient> _eventsClients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AmazonDynamoDBClient> _dynamoClients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Amazon.DynamoDBStreams.AmazonDynamoDBStreamsClient> _streamsClients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AmazonS3Client> _s3Clients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AmazonIdentityManagementServiceClient> _iamClients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AmazonSecurityTokenServiceClient> _stsClients = new(StringComparer.Ordinal);
    private readonly FidelityStopwatch _clock;
    private readonly TimeSpan _budget;
    private readonly CancellationTokenSource _stopPump;
    private readonly SynchronizationContext? _previousSyncContext;
    private readonly DeterministicSyncContext _syncContext;
    private readonly Channel<(SendOrPostCallback? Callback, object? State)> _work = Channel.CreateUnbounded<(SendOrPostCallback?, object?)>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource _pumpStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenRegistration _stopPumpRegistration;
    private Task? _loop;
    private int _loopStarted;
    private int _queuedWorkItems;
    private int _syncWorkersRunning;
    private int _delayCount;
    private int _disposed;
    private readonly RequestLatencyHandler _handler;
    private readonly RequestLatencyHandler _snsHandler;
    private readonly RequestLatencyHandler _eventsHandler;
    private readonly RequestLatencyHandler _dynamoHandler;
    private readonly RequestLatencyHandler _streamsHandler;
    private readonly RequestLatencyHandler _s3Handler;
    private readonly RequestLatencyHandler _iamHandler;
    private readonly RequestLatencyHandler _stsHandler;
    private readonly IDisposable _noTraceContext;
    private readonly Dictionary<object, DateTimeOffset> _delayDeadlines = [];
    private readonly ConcurrentDictionary<object, Task> _pendingWaitTasks = new();
    private readonly Lock _pumpGate = new();
    private int _threadsRunning;
    private int _requestsInFlight;
    private int _callsInFlight;
    private int _concurrentSections;

    public FidelityContext(int budgetMilliseconds = BudgetMilliseconds, CancellationToken cancellationToken = default)
    {
        SdkCallCustomizer.EnsureRegistered();
        _budget = TimeSpan.FromMilliseconds(budgetMilliseconds);
        CancellationToken = cancellationToken;
        // A cancelled check stops the clock: nothing it waits on will move again.
        _stopPump = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _stopPumpRegistration = _stopPump.Token.Register(static s => ((TaskCompletionSource)s!).TrySetResult(), _pumpStopped);
        Time = new VirtualClock(this, DateTimeOffset.UtcNow);
        _clock = new FidelityStopwatch(Time);
        Cloud = new InMemoryAwsCloud
        {
            CurrentRegion = DefaultRegion,
            TimeProvider = Time,
            IamEnforcement = IamEnforcement.Strict,
            // As in AWS, only existing KMS keys work.
            KmsKeyAliases = new HashSet<string>(StringComparer.Ordinal),

            // As in AWS, S3 authenticates requests signed with the checks' credentials (access key
            // "test", secret "test"): their signatures, request times and presigned URL expiries.
            SecretAccessKeys = new Dictionary<string, string>(StringComparer.Ordinal) { ["test"] = "test" },

            // As in AWS, a vector index UpdateTable adds is CREATING for a while (allocating, then
            // backfilling) before it is ACTIVE. AWS takes minutes; this is short enough for a
            // check's budget and long enough for a check to see each phase.
            DynamoDbVectorIndexCreationDelay = TimeSpan.FromSeconds(10),

            // As in AWS, tables pass through CREATING, UPDATING and DELETING, and global indexes
            // through CREATING and DELETING, and the checks see each status and the refusals that
            // go with it. AWS takes seconds to minutes; the checks' waiters poll every second or two.
            DynamoDbTransitionDelay = TimeSpan.FromSeconds(2),

            // As in AWS, an S3 Metadata configuration's tables are CREATING for a while before they
            // are ACTIVE, and S3 refuses to update them meanwhile. AWS takes about a minute; the
            // checks poll every few seconds, and some for no more than 5 of them within the budget.
            S3MetadataTableCreationDelay = TimeSpan.FromSeconds(5),
        };
        // The HTTP endpoints the cloud calls (API destinations, OAuth token requests) are the check's
        // own stand-ins (HttpEndpoints); nothing reaches the network.
        HttpEndpoints.Cloud = Cloud;
        Cloud.HttpClient = new HttpClient(HttpEndpoints, disposeHandler: false);
        Cloud.OnWaitingReceiveChanged = WakeLoopIfWaiting;
        Cloud.OnBackgroundWorkIdle = WakeLoopIfWaiting;
        _handler = new RequestLatencyHandler(this, AwsServiceType.Sqs);
        _snsHandler = new RequestLatencyHandler(this, AwsServiceType.Sns);
        _eventsHandler = new RequestLatencyHandler(this, AwsServiceType.EventBridge);
        _dynamoHandler = new RequestLatencyHandler(this, AwsServiceType.DynamoDb);
        _streamsHandler = new RequestLatencyHandler(this, AwsServiceType.DynamoDbStreams);
        _s3Handler = new RequestLatencyHandler(this, AwsServiceType.S3);
        _iamHandler = new RequestLatencyHandler(this, AwsServiceType.Iam);
        _stsHandler = new RequestLatencyHandler(this, AwsServiceType.Sts);
        _previousSyncContext = SynchronizationContext.Current;
        _syncContext = new DeterministicSyncContext(this);
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        CurrentContext.Value = this;

        // boto3 sends no trace context. The test run's SDK tracing would otherwise add a traceparent
        // message attribute to every Publish and an AWSTraceHeader to every SendMessage, which count
        // against the attribute and size limits the checks grade.
        _noTraceContext = AwsSdkTracing.SuppressPropagation();
    }

    /// <summary>The clock's pump, which ends once the check is cancelled or disposed.</summary>
    internal Task Pump => _pumpStopped.Task;

    private bool HasTimeWaiters => Volatile.Read(ref _delayCount) > 0 || Cloud.WaitingReceiveCount > 0;

    private void EnsureLoopStarted()
    {
        if (Volatile.Read(ref _loopStarted) == 0
            && Interlocked.CompareExchange(ref _loopStarted, 1, 0) == 0)
        {
            using (ExecutionContext.SuppressFlow())
            {
                _loop = Task.Run(RunLoopAsync);
            }
        }
    }

    private void WakeLoop()
    {
        if (Volatile.Read(ref _disposed) != 0 || _stopPump.IsCancellationRequested)
        {
            return;
        }

        EnsureLoopStarted();
        _work.Writer.TryWrite((null, null));
    }

    private void WakeLoopIfWaiting()
    {
        if (HasTimeWaiters)
        {
            WakeLoop();
        }
    }

    internal Task YieldAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _syncContext.Post(static s => ((TaskCompletionSource)s!).TrySetResult(), tcs);
        return tcs.Task;
    }

    internal Task RunAsyncWorker(Func<Task?> function, CancellationToken cancellationToken)
    {
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : CancellationToken;
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ec = ExecutionContext.Capture();
        _syncContext.Post(ignored =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }

            if (ec is not null)
            {
                ExecutionContext.Run(ec, static state =>
                {
                    var (fn, completion) = ((Func<Task?>, TaskCompletionSource))state!;
                    _ = RunCore(fn, completion);
                }, (function, tcs));
            }
            else
            {
                _ = RunCore(function, tcs);
            }
        }, null);
        return tcs.Task;

        static async Task RunCore(Func<Task?> fn, TaskCompletionSource completion)
        {
            try
            {
                var task = fn();
                if (task is not null)
                {
                    await task;
                }

                completion.TrySetResult();
            }
            catch (OperationCanceledException oce)
            {
                completion.TrySetCanceled(oce.CancellationToken);
            }
#pragma warning disable CA1031 // Propagated to the returned Task.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                completion.TrySetException(ex);
            }
        }
    }

    internal Task<TResult> RunAsyncWorker<TResult>(Func<Task<TResult>?> function, CancellationToken cancellationToken)
    {
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : CancellationToken;
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TResult>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ec = ExecutionContext.Capture();
        _syncContext.Post(ignored =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }

            if (ec is not null)
            {
                ExecutionContext.Run(ec, static state =>
                {
                    var (fn, completion) = ((Func<Task<TResult>?>, TaskCompletionSource<TResult>))state!;
                    _ = RunCore(fn, completion);
                }, (function, tcs));
            }
            else
            {
                _ = RunCore(function, tcs);
            }
        }, null);
        return tcs.Task;

        static async Task RunCore(Func<Task<TResult>?> fn, TaskCompletionSource<TResult> completion)
        {
            try
            {
                var task = fn();
                var result = task is not null ? await task : default!;
                completion.TrySetResult(result);
            }
            catch (OperationCanceledException oce)
            {
                completion.TrySetCanceled(oce.CancellationToken);
            }
#pragma warning disable CA1031 // Propagated to the returned Task.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                completion.TrySetException(ex);
            }
        }
    }

    internal Task RunSyncWorker(Action action, CancellationToken cancellationToken)
    {
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : CancellationToken;
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        Interlocked.Increment(ref _syncWorkersRunning);
        var started = 0;
        var task = Task.Run(() =>
        {
            Interlocked.Exchange(ref started, 1);
            try
            {
                action();
            }
            finally
            {
                if (Interlocked.Decrement(ref _syncWorkersRunning) == 0)
                {
                    WakeLoopIfWaiting();
                }
            }
        }, cancellationToken);
        task.ContinueWith(_ =>
        {
            if (Interlocked.Exchange(ref started, 1) == 0 && Interlocked.Decrement(ref _syncWorkersRunning) == 0)
            {
                WakeLoopIfWaiting();
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    internal Task<TResult> RunSyncWorker<TResult>(Func<TResult> function, CancellationToken cancellationToken)
    {
        cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : CancellationToken;
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TResult>(cancellationToken);
        }

        Interlocked.Increment(ref _syncWorkersRunning);
        var started = 0;
        var task = Task.Run(() =>
        {
            Interlocked.Exchange(ref started, 1);
            try
            {
                return function();
            }
            finally
            {
                if (Interlocked.Decrement(ref _syncWorkersRunning) == 0)
                {
                    WakeLoopIfWaiting();
                }
            }
        }, cancellationToken);
        task.ContinueWith(_ =>
        {
            if (Interlocked.Exchange(ref started, 1) == 0 && Interlocked.Decrement(ref _syncWorkersRunning) == 0)
            {
                WakeLoopIfWaiting();
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    private sealed class DeterministicSyncContext(FidelityContext context) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            if (Volatile.Read(ref context._disposed) != 0)
            {
                ThreadPool.UnsafeQueueUserWorkItem(static s => s.d(s.state), (d, state), preferLocal: false);
                return;
            }

            Interlocked.Increment(ref context._queuedWorkItems);
            context.EnsureLoopStarted();
            context._work.Writer.TryWrite((d, state));
        }

        public override SynchronizationContext CreateCopy() => this;
    }

    /// <summary>The context of the check running on this async flow, for <see cref="FidelityTime"/>.</summary>
    internal static FidelityContext Current =>
        CurrentContext.Value ?? throw new InvalidOperationException("No FidelityContext has been created on this async flow.");

    /// <summary>The check's virtual clock, which its cloud runs on.</summary>
    public FakeTimeProvider Time { get; }

    public InMemoryAwsCloud Cloud { get; }

    /// <summary>The HTTP endpoints the cloud can reach (see <see cref="FidelityHttpEndpoints"/>).</summary>
    public FidelityHttpEndpoints HttpEndpoints { get; } = new();

    /// <summary><c>ctx.region</c>.</summary>
    public string Region => Cloud.CurrentRegion;

    /// <summary><c>ctx.account</c>, and what <c>sts.get_caller_identity()["Account"]</c> answers.</summary>
    public string Account => Cloud.CurrentAccountId;

    /// <summary>
    /// The test's token, cancelled when its real-time <see cref="HangTimeoutMilliseconds"/> elapses or
    /// the run is stopped. It cancels everything the check waits on through the context: its
    /// requests (a long poll included), <see cref="FidelityTime.Delay"/> and
    /// <see cref="FidelityTime.WaitAsync"/>, and the <see cref="FidelityTime.Run(Action, CancellationToken)"/>
    /// workers not started yet. It also stops the clock.
    /// </summary>
    public CancellationToken CancellationToken { get; }

    /// <summary><c>ctx.client("sqs")</c>: the default client, in <see cref="Region"/>.</summary>
    public AmazonSQSClient Sqs => Client();

    /// <summary>
    /// <c>ctx.client("sqs", region=..., endpoint_url=...)</c>. Clients are cached per combination,
    /// like the runner's. Every client talks to this context's single cloud.
    /// </summary>
    /// <param name="region">The client's signing region; defaults to <see cref="Region"/>.</param>
    /// <param name="serviceUrl">An endpoint override, e.g. the scheme and host of a QueueUrl.</param>
    /// <param name="unsigned">True for <c>Config(signature_version=UNSIGNED)</c>.</param>
    /// <param name="credentials">The credentials the client signs with (<c>creds=</c>).</param>
    public AmazonSQSClient Client(string? region = null, string? serviceUrl = null, bool unsigned = false, AWSCredentials? credentials = null)
    {
        region ??= Region;
        serviceUrl ??= $"https://sqs.{region}.amazonaws.com";
        var key = $"{region}|{serviceUrl}|{unsigned}|{CredentialsKey(credentials)}";
        if (_clients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new AmazonSQSConfig
        {
            ServiceURL = serviceUrl,
            AuthenticationRegion = region,
            MaxErrorRetry = 0,
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_handler),
        };
        var client = new AmazonSQSClient(unsigned ? new AnonymousAWSCredentials() : credentials ?? new BasicAWSCredentials("test", "test"), config);
        _clients[key] = client;
        return client;
    }

    /// <summary><c>ctx.client("sns")</c>: the default SNS client, in <see cref="Region"/>.</summary>
    public AmazonSimpleNotificationServiceClient Sns => SnsClient();

    /// <summary>
    /// <c>ctx.client("sns", region=...)</c>. Clients are cached per combination, like the runner's.
    /// Every client talks to this context's single cloud.
    /// </summary>
    /// <param name="region">The client's signing region; defaults to <see cref="Region"/>.</param>
    /// <param name="serviceUrl">An endpoint override.</param>
    /// <param name="credentials">The credentials the client signs with (<c>creds=</c>).</param>
    public AmazonSimpleNotificationServiceClient SnsClient(string? region = null, string? serviceUrl = null, AWSCredentials? credentials = null)
    {
        region ??= Region;
        serviceUrl ??= $"https://sns.{region}.amazonaws.com";
        var key = $"{region}|{serviceUrl}|{CredentialsKey(credentials)}";
        if (_snsClients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new AmazonSimpleNotificationServiceConfig
        {
            ServiceURL = serviceUrl,
            AuthenticationRegion = region,
            MaxErrorRetry = 0,
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_snsHandler),
        };
        var client = new AmazonSimpleNotificationServiceClient(credentials ?? new BasicAWSCredentials("test", "test"), config);
        _snsClients[key] = client;
        return client;
    }

    /// <summary><c>ctx.client("events")</c>: the default EventBridge client, in <see cref="Region"/>.</summary>
    public AmazonEventBridgeClient Events => EventsClient();

    /// <summary>
    /// <c>ctx.client("events", region=...)</c>. Clients are cached per combination, like the runner's.
    /// Every client talks to this context's single cloud.
    /// </summary>
    /// <param name="region">The client's signing region; defaults to <see cref="Region"/>.</param>
    /// <param name="serviceUrl">An endpoint override.</param>
    /// <param name="credentials">The credentials the client signs with (<c>creds=</c>).</param>
    public AmazonEventBridgeClient EventsClient(string? region = null, string? serviceUrl = null, AWSCredentials? credentials = null)
    {
        region ??= Region;
        serviceUrl ??= $"https://events.{region}.amazonaws.com";
        var key = $"{region}|{serviceUrl}|{CredentialsKey(credentials)}";
        if (_eventsClients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new AmazonEventBridgeConfig
        {
            ServiceURL = serviceUrl,
            AuthenticationRegion = region,
            MaxErrorRetry = 0,
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_eventsHandler),
        };
        var client = new AmazonEventBridgeClient(credentials ?? new BasicAWSCredentials("test", "test"), config);
        _eventsClients[key] = client;
        return client;
    }

    /// <summary><c>ctx.client("dynamodb")</c>: the default DynamoDB client, in <see cref="Region"/>.</summary>
    public AmazonDynamoDBClient Dynamo => DynamoClient();

    /// <summary>
    /// <c>ctx.client("dynamodb", region=..., config=Config(retries=...))</c>. Clients are cached per
    /// combination, like the runner's. Every client talks to this context's single cloud.
    /// </summary>
    /// <param name="region">The client's signing region; defaults to <see cref="Region"/>.</param>
    /// <param name="maxAttempts">
    /// botocore's <c>max_attempts</c> (or <c>total_max_attempts</c>): attempts in all, retries
    /// included. The runner's clients use standard-mode retries with 3 attempts, which retry
    /// throttling and transient faults but never the 4xx a check asserts on.
    /// </param>
    /// <param name="serviceUrl">An endpoint override.</param>
    /// <param name="accessKey">The access key the client signs with (<c>creds=</c>).</param>
    /// <param name="credentials">The credentials the client signs with, in place of <paramref name="accessKey"/>.</param>
    public AmazonDynamoDBClient DynamoClient(string? region = null, int maxAttempts = 3, string? serviceUrl = null, string accessKey = "test", AWSCredentials? credentials = null)
    {
        region ??= Region;
        serviceUrl ??= $"https://dynamodb.{region}.amazonaws.com";
        var key = $"{region}|{serviceUrl}|{maxAttempts}|{accessKey}|{CredentialsKey(credentials)}";
        if (_dynamoClients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new AmazonDynamoDBConfig
        {
            ServiceURL = serviceUrl,
            AuthenticationRegion = region,
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = Math.Max(0, maxAttempts - 1),
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_dynamoHandler),
        };
        var client = WithoutRetryBackoff(config, () => new AmazonDynamoDBClient(credentials ?? new BasicAWSCredentials(accessKey, "test"), config));
        _dynamoClients[key] = client;
        return client;
    }

    /// <summary><c>ctx.client("dynamodbstreams")</c>: the default DynamoDB Streams client, in <see cref="Region"/>.</summary>
    public Amazon.DynamoDBStreams.AmazonDynamoDBStreamsClient DynamoStreams => DynamoStreamsClient();

    /// <summary><c>ctx.client("dynamodbstreams", region=..., creds=...)</c>, cached per combination like the runner's.</summary>
    public Amazon.DynamoDBStreams.AmazonDynamoDBStreamsClient DynamoStreamsClient(string? region = null, AWSCredentials? credentials = null)
    {
        region ??= Region;
        var key = $"{region}|{CredentialsKey(credentials)}";
        if (_streamsClients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new Amazon.DynamoDBStreams.AmazonDynamoDBStreamsConfig
        {
            ServiceURL = $"https://streams.dynamodb.{region}.amazonaws.com",
            AuthenticationRegion = region,
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = 2,
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_streamsHandler),
        };
        var client = WithoutRetryBackoff(config, () => new Amazon.DynamoDBStreams.AmazonDynamoDBStreamsClient(credentials ?? new BasicAWSCredentials("test", "test"), config));
        _streamsClients[key] = client;
        return client;
    }

    /// <summary><c>ctx.client("s3")</c>: the default S3 client, in <see cref="Region"/>.</summary>
    public AmazonS3Client S3 => S3Client();

    /// <summary>
    /// <c>ctx.client("s3", config=Config(s3={"disable_s3_express_session_auth": True}))</c>: the checks'
    /// <c>_s3_control(ctx)</c>, for a directory bucket's control calls, which AWS serves without an S3
    /// Express session (signed with the account's own credentials, never a CreateSession token).
    /// </summary>
    public AmazonS3Client S3Control => S3Client(disableS3ExpressSessionAuth: true);

    /// <summary>
    /// <c>ctx.client("s3", region=..., config=Config(...))</c>. Clients are cached per combination, like
    /// the runner's, and retry as the runner's do (standard mode, 3 attempts). As boto3 does against AWS,
    /// they address buckets virtual-hosted style (<c>bucket.s3.region.amazonaws.com</c>) unless
    /// <paramref name="pathStyle"/> is set, and compute and validate checksums when supported.
    /// </summary>
    /// <param name="region">The client's region; defaults to <see cref="Region"/>.</param>
    /// <param name="pathStyle">True for <c>Config(s3={"addressing_style": "path"})</c>.</param>
    /// <param name="unsigned">True for <c>Config(signature_version=UNSIGNED)</c>.</param>
    /// <param name="maxAttempts">botocore's <c>max_attempts</c>: attempts in all, retries included.</param>
    /// <param name="requestChecksumCalculation">botocore's <c>request_checksum_calculation</c>.</param>
    /// <param name="accessKey">The access key the client signs with.</param>
    /// <param name="plainHttp">True for an <c>endpoint_url</c> with the <c>http</c> scheme: requests go without TLS.</param>
    /// <param name="disableS3ExpressSessionAuth">botocore's <c>disable_s3_express_session_auth</c>.</param>
    /// <param name="fresh">
    /// True for a client of its own, never cached (a check's <c>ctx.client("s3", config=Config(connect_timeout=30))</c>):
    /// it holds no S3 Express session another client opened.
    /// </param>
    /// <param name="credentials">The credentials the client signs with (<c>creds=</c>), in place of <paramref name="accessKey"/>.</param>
    public AmazonS3Client S3Client(
        string? region = null,
        bool pathStyle = false,
        bool unsigned = false,
        int maxAttempts = 3,
        RequestChecksumCalculation? requestChecksumCalculation = null,
        string accessKey = "test",
        bool plainHttp = false,
        bool disableS3ExpressSessionAuth = false,
        bool fresh = false,
        AWSCredentials? credentials = null)
    {
        region ??= Region;
        var key = fresh
            ? Guid.NewGuid().ToString("N")
            : $"{region}|{pathStyle}|{unsigned}|{maxAttempts}|{requestChecksumCalculation}|{accessKey}|{plainHttp}|{disableS3ExpressSessionAuth}|{CredentialsKey(credentials)}";
        if (_s3Clients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new AmazonS3Config
        {
            RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(region),
            ForcePathStyle = pathStyle,
            UseHttp = plainHttp,
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = Math.Max(0, maxAttempts - 1),
            HttpClientFactory = new VirtualTimeHttpClientFactory(_s3Handler),
            DisableS3ExpressSessionAuth = disableS3ExpressSessionAuth,
            IgnoreConfiguredEndpointUrls = true,
        };
        if (requestChecksumCalculation is { } calculation)
        {
            config.RequestChecksumCalculation = calculation;
        }

        var signer = unsigned ? new AnonymousAWSCredentials() : credentials ?? new BasicAWSCredentials(accessKey, "test");
        var sessions = new VirtualTimeS3ExpressSessions(Time);
        config.S3ExpressCredentialProvider = sessions;
        var client = WithoutRetryBackoff(config, () => new AmazonS3Client(signer, config));
        sessions.Client = client;
        _s3Clients[key] = client;
        return client;
    }

    /// <summary>
    /// <c>ctx.client("s3")</c> with a handler on botocore's <c>before-sign.s3.*</c> event: a new S3
    /// client (never cached) that runs <paramref name="beforeSign"/> on every request (every attempt)
    /// once it is marshalled, its checksum headers included, and just before it is signed, so the hook
    /// can read the body and rewrite headers as the checks' <c>before-sign</c> and <c>before-call</c>
    /// handlers do. The hook sees each operation's request; it filters by
    /// <see cref="Amazon.Runtime.Internal.IRequest.OriginalRequest"/> itself.
    /// </summary>
    public AmazonS3Client S3ClientBeforeSign(Action<Amazon.Runtime.Internal.IRequest> beforeSign)
    {
        var config = new AmazonS3Config
        {
            RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(Region),
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = 2,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_s3Handler),
            IgnoreConfiguredEndpointUrls = true,
        };
        var sessions = new VirtualTimeS3ExpressSessions(Time);
        config.S3ExpressCredentialProvider = sessions;
        var client = WithoutRetryBackoff(config, () => new BeforeSignS3Client(new BasicAWSCredentials("test", "test"), config, beforeSign));
        sessions.Client = client;
        OnCleanup(() =>
        {
            client.Dispose();
            return Task.CompletedTask;
        });
        return client;
    }

    /// <summary>
    /// <c>ctx.client("s3")</c> with a handler on botocore's <c>before-send.s3.*</c> event: a new S3
    /// client (never cached) that runs <paramref name="beforeSend"/> on every HTTP request it sends,
    /// signed and ready for the wire, so the hook can replace what goes out (its body) as the checks'
    /// <c>before-send</c> handlers do. <paramref name="afterReceive"/>, when given, sees each response
    /// (its body buffered) before the SDK reads it, for what botocore keeps of an error and the .NET SDK
    /// drops. <paramref name="requestChecksumCalculation"/> is botocore's <c>request_checksum_calculation</c>.
    /// </summary>
    public AmazonS3Client S3ClientBeforeSend(
        Func<HttpRequestMessage, Task> beforeSend,
        RequestChecksumCalculation? requestChecksumCalculation = null,
        Func<HttpResponseMessage, Task>? afterReceive = null)
    {
        var config = new AmazonS3Config
        {
            RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(Region),
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = 2,
            HttpClientFactory = new BeforeSendHttpClientFactory(new BeforeSendHandler(beforeSend, afterReceive) { InnerHandler = _s3Handler }),
            IgnoreConfiguredEndpointUrls = true,
        };
        if (requestChecksumCalculation is { } calculation)
        {
            config.RequestChecksumCalculation = calculation;
        }

        var sessions = new VirtualTimeS3ExpressSessions(Time);
        config.S3ExpressCredentialProvider = sessions;
        var client = WithoutRetryBackoff(config, () => new AmazonS3Client(new BasicAWSCredentials("test", "test"), config));
        sessions.Client = client;
        OnCleanup(() =>
        {
            client.Dispose();
            return Task.CompletedTask;
        });
        return client;
    }

    /// <summary>
    /// <c>ctx.client("s3", creds=...)</c> with botocore's S3 Express identity cache replaced: a new S3
    /// client (never cached) that signs every directory bucket request with the session
    /// <paramref name="sessions"/> resolves, instead of minting its own with CreateSession.
    /// </summary>
    public AmazonS3Client S3SessionClient(Amazon.S3.IS3ExpressCredentialProvider sessions, AWSCredentials credentials)
    {
        var config = new AmazonS3Config
        {
            RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(Region),
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = 2,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_s3Handler),
            S3ExpressCredentialProvider = sessions,
            IgnoreConfiguredEndpointUrls = true,
        };
        var client = WithoutRetryBackoff(config, () => new AmazonS3Client(credentials, config));
        OnCleanup(() =>
        {
            client.Dispose();
            return Task.CompletedTask;
        });
        return client;
    }

    /// <summary><c>ctx.client("iam")</c>: the default IAM client, the account's root user.</summary>
    public AmazonIdentityManagementServiceClient Iam => IamClient();

    /// <summary>
    /// <c>ctx.client("iam", creds=..., config=Config(...))</c>. Clients are cached per combination, like
    /// the runner's, and retry as the runner's do (standard mode, 3 attempts). IAM is global: it has one
    /// endpoint, which signs for <c>us-east-1</c>.
    /// </summary>
    /// <param name="region">The client's region, which resolves to the same global endpoint as any other.</param>
    /// <param name="credentials">The credentials the client signs with: an IAM user's access key, or a session's.</param>
    /// <param name="maxAttempts">botocore's <c>max_attempts</c>: attempts in all, retries included.</param>
    /// <param name="unsigned">True for <c>Config(signature_version=UNSIGNED)</c>.</param>
    public AmazonIdentityManagementServiceClient IamClient(
        string? region = null, AWSCredentials? credentials = null, int maxAttempts = 3, bool unsigned = false)
    {
        var key = $"{region}|{CredentialsKey(credentials)}|{maxAttempts}|{unsigned}";
        if (_iamClients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new AmazonIdentityManagementServiceConfig
        {
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = Math.Max(0, maxAttempts - 1),
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_iamHandler),
        };
        if (region is null)
        {
            config.ServiceURL = "https://iam.amazonaws.com";
            config.AuthenticationRegion = "us-east-1";
        }
        else
        {
            // The SDK resolves the endpoint itself, as botocore does.
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(region);
        }

        var signer = unsigned ? new AnonymousAWSCredentials() : credentials ?? new BasicAWSCredentials("test", "test");
        var client = WithoutRetryBackoff(config, () => new AmazonIdentityManagementServiceClient(signer, config));
        _iamClients[key] = client;
        return client;
    }

    /// <summary><c>ctx.client("sts")</c>: the default STS client, in <see cref="Region"/>, the account's root user.</summary>
    public AmazonSecurityTokenServiceClient Sts => StsClient();

    /// <summary>
    /// <c>ctx.client("sts", region=..., creds=..., config=Config(...))</c>. Clients are cached per
    /// combination, like the runner's, and retry as the runner's do (standard mode, 3 attempts).
    /// </summary>
    /// <param name="region">The client's region; defaults to <see cref="Region"/>.</param>
    /// <param name="credentials">The credentials the client signs with: an IAM user's access key, or a session's.</param>
    /// <param name="maxAttempts">botocore's <c>max_attempts</c>: attempts in all, retries included.</param>
    /// <param name="unsigned">True for <c>Config(signature_version=UNSIGNED)</c>.</param>
    public AmazonSecurityTokenServiceClient StsClient(string? region = null, AWSCredentials? credentials = null, int maxAttempts = 3, bool unsigned = false)
    {
        region ??= Region;
        var key = $"{region}|{CredentialsKey(credentials)}|{maxAttempts}|{unsigned}";
        if (_stsClients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var config = new AmazonSecurityTokenServiceConfig
        {
            ServiceURL = $"https://sts.{region}.amazonaws.com",
            AuthenticationRegion = region,
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = Math.Max(0, maxAttempts - 1),
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new VirtualTimeHttpClientFactory(_stsHandler),
        };
        var signer = unsigned ? new AnonymousAWSCredentials() : credentials ?? new BasicAWSCredentials("test", "test");
        var client = WithoutRetryBackoff(config, () => new AmazonSecurityTokenServiceClient(signer, config));
        _stsClients[key] = client;
        return client;
    }

    /// <summary>What tells credentials apart in a client's cache key; empty for the default ones.</summary>
    private static string CredentialsKey(AWSCredentials? credentials) =>
        credentials?.GetCredentials() is { } keys ? $"{keys.AccessKey} {keys.SecretKey} {keys.Token}" : "";

    /// <summary>
    /// Creates a client whose retries don't sleep in real time (see <see cref="NoBackoffRetryPolicy"/>):
    /// <see cref="SdkCallCustomizer"/> gives the pipeline built while <paramref name="create"/> runs the
    /// policy for <paramref name="config"/>.
    /// </summary>
    private static T WithoutRetryBackoff<T>(ClientConfig config, Func<T> create)
    {
        ClientUnderConstruction = config;
        try
        {
            return create();
        }
        finally
        {
            ClientUnderConstruction = null;
        }
    }

    /// <summary>
    /// A role ARN for a check that creates an IAM role only to put its ARN on a target or in a configuration
    /// that no service assumes it for. The cloud doesn't look for such a role, so it isn't created. See
    /// <see cref="ServiceRole"/> for one that is assumed.
    /// </summary>
    public string RoleArn(string roleName) => $"arn:aws:iam::{Account}:role/{roleName}";

    /// <summary>
    /// <c>iam.create_role</c> for a role <paramref name="service"/> assumes (on <paramref name="condition"/>, a trust
    /// policy statement's <c>Condition</c>, if any), with <c>iam.put_role_policy</c> when the check gives it
    /// <paramref name="permissions"/>. Answers its ARN.
    /// </summary>
    public async Task<string> ServiceRole(string roleName, string service, string? permissions = null, string? condition = null)
    {
        const string policyName = "permissions";
        var trust = $$"""
            {"Version": "2012-10-17", "Statement": [{"Effect": "Allow", "Principal": {"Service": "{{service}}"}, "Action": "sts:AssumeRole"
            {{(condition is null ? "" : $", \"Condition\": {condition}")}}}]}
            """;
        var arn = (await Iam.CreateRoleAsync(new Amazon.IdentityManagement.Model.CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trust })).Role.Arn;
        OnCleanup(() => Iam.DeleteRoleAsync(new Amazon.IdentityManagement.Model.DeleteRoleRequest { RoleName = roleName }));
        if (permissions is not null)
        {
            await Iam.PutRolePolicyAsync(new Amazon.IdentityManagement.Model.PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = permissions });
            OnCleanup(() => Iam.DeleteRolePolicyAsync(new Amazon.IdentityManagement.Model.DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName }));
        }

        return arn;
    }

    /// <summary>
    /// A Route 53 health check ARN for a check that creates a health check only to put its ARN on a
    /// global endpoint's routing config. The cloud models no Route 53: it accepts any well-formed health
    /// check ARN and never evaluates it, so the endpoint is always healthy.
    /// </summary>
    public static string HealthCheckArn() => $"arn:aws:route53:::healthcheck/{Guid.NewGuid()}";

    /// <summary>
    /// <c>ctx.client("sts").get_caller_identity()["Arn"]</c>: the runner's own credentials,
    /// which are no IAM user's, so they are the account's root user.
    /// </summary>
    public string CallerArn => $"arn:aws:iam::{Account}:root";

    /// <summary>
    /// <c>ctx.published_url_mismatch(url)</c>: why a data-plane URL the cloud published (an SNS
    /// <c>SigningCertURL</c> or <c>UnsubscribeURL</c>) is unusable, or <see langword="null"/>. The
    /// runner also refuses URLs that point at real AWS hosts; here every AWS host is served by the
    /// cloud, so only the shape is graded.
    /// </summary>
    public static string? PublishedUrlMismatch(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return $"the published data-plane endpoint is not a URL with a host: '{url}'";
        }

        return uri.Scheme is "http" or "https" ? null : $"the published endpoint '{url}' is not http(s)";
    }

    /// <summary>
    /// Fetches a data-plane URL the cloud published (<c>urllib.request.urlopen(url)</c> after
    /// <c>ctx.endpoint_route(url)</c>), through the cloud's SNS handler.
    /// </summary>
    public async Task<HttpResponseMessage> GetPublishedUrl(string url, CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient(_snsHandler, disposeHandler: false);
        return await http.GetAsync(new Uri(url), cancellationToken);
    }

    /// <summary>
    /// An <see cref="HttpClient"/> that sends raw HTTP requests straight to the cloud's handler for
    /// <paramref name="service"/>, for checks that POST hand-built requests instead of using an SDK client.
    /// </summary>
    public HttpClient RawHttpClient(AwsServiceType service = AwsServiceType.Sqs)
    {
        var host = service switch
        {
            AwsServiceType.Sns => "sns",
            AwsServiceType.EventBridge => "events",
            AwsServiceType.DynamoDb => "dynamodb",
            AwsServiceType.DynamoDbStreams => "streams.dynamodb",
            AwsServiceType.S3 => "s3",
            AwsServiceType.Iam => "iam",
            AwsServiceType.Sts => "sts",
            _ => "sqs",
        };
#pragma warning disable CA2000 // The HttpClient owns and disposes the handler.
        var client = new HttpClient(new RequestLatencyHandler(this, service))
#pragma warning restore CA2000
        {
            BaseAddress = new Uri(service == AwsServiceType.Iam ? "https://iam.amazonaws.com/" : $"https://{host}.{Region}.amazonaws.com/"),
        };
        OnCleanup(() =>
        {
            client.Dispose();
            return Task.CompletedTask;
        });
        return client;
    }

    /// <summary>
    /// Marks a section where the check runs workers concurrently, as the Python check does with
    /// threads. Inside it, every request pauses as concurrent requests do, even when it happens to
    /// be the only one in flight: on a busy thread pool the other workers may not have been
    /// scheduled yet, and one worker could otherwise finish the whole job alone.
    /// </summary>
    public IDisposable Concurrently()
    {
        Interlocked.Increment(ref _concurrentSections);
        return new ConcurrentSection(this);
    }

    private sealed class ConcurrentSection(FidelityContext context) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Interlocked.Decrement(ref context._concurrentSections);
            }
        }
    }

    /// <summary><c>ctx.unique_name(prefix)</c>: the prefix plus 12 random hex characters.</summary>
    public static string UniqueName(string prefix = "sim2real-") => prefix + Guid.NewGuid().ToString("N")[..12];

    /// <summary><c>ctx.on_cleanup(fn)</c>: runs after the check, last registered first; errors are ignored.</summary>
    public void OnCleanup(Func<Task> cleanup) => _cleanups.Add(cleanup);

    /// <summary>
    /// Waits <paramref name="delay"/> of virtual time, moving the clock on while waiting. Cancelled by
    /// <paramref name="cancellationToken"/> or the check's <see cref="CancellationToken"/>.
    /// </summary>
    public async Task Delay(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        using var linked = cancellationToken.CanBeCanceled && CancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, CancellationToken)
            : null;
        cancellationToken = linked?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : CancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (delay <= TimeSpan.Zero)
        {
            await Task.Yield();
            return;
        }

        // Completed off the advance call stack via _syncContext.Post, which increments _queuedWorkItems
        // synchronously inside TrySetResult before Time.Advance returns.
        var due = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = new object();
        ITimer timer;

        lock (_pumpGate)
        {
            lock (_delayDeadlines)
            {
                _delayDeadlines[token] = Time.GetUtcNow() + delay;
                Volatile.Write(ref _delayCount, _delayDeadlines.Count);
            }

            timer = Time.CreateTimer(_ => due.TrySetResult(), null, delay, Timeout.InfiniteTimeSpan);
        }

        WakeLoop();

        try
        {
            using var disposeTimer = timer;
            // A cancelled delay stops holding the clock at once, not when its continuation runs.
            await using var registration = cancellationToken.Register(() =>
            {
                lock (_delayDeadlines)
                {
                    _delayDeadlines.Remove(token);
                    Volatile.Write(ref _delayCount, _delayDeadlines.Count);
                }

                due.TrySetCanceled(cancellationToken);
            });
            await due.Task;
        }
        finally
        {
            lock (_delayDeadlines)
            {
                _delayDeadlines.Remove(token);
                Volatile.Write(ref _delayCount, _delayDeadlines.Count);
            }
        }
    }

    internal async Task<bool> WaitForTaskAsync(Task task, TimeSpan timeout)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (task.IsCompleted)
        {
            return true;
        }

        using var stop = new CancellationTokenSource();
        var winner = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitToken = new object();
        _pendingWaitTasks[waitToken] = task;

        try
        {
            _ = CompleteWhenTaskEndsAsync(task, winner);
            _ = CompleteWhenDelayEndsAsync(Delay(timeout, stop.Token), winner);

            var finished = await winner.Task;
            if (!finished)
            {
                // A cancelled check ends the delay early: that is no timeout.
                CancellationToken.ThrowIfCancellationRequested();
            }

            return finished;
        }
        finally
        {
            _pendingWaitTasks.TryRemove(waitToken, out _);
            // Cancelling the delay releases its deadline before Cancel returns, so the clock stops moving for it now.
#pragma warning disable CA1849 // CancelAsync would release the deadline later, on another thread.
            stop.Cancel();
#pragma warning restore CA1849
        }

        static async Task CompleteWhenTaskEndsAsync(Task target, TaskCompletionSource<bool> result)
        {
            try
            {
                await target;
            }
#pragma warning disable CA1031 // WaitAsync does not observe target's exception; the caller awaits target separately.
            catch (Exception)
#pragma warning restore CA1031
            {
            }

            result.TrySetResult(true);
        }

        static async Task CompleteWhenDelayEndsAsync(Task delayTask, TaskCompletionSource<bool> result)
        {
            try
            {
                await delayTask;
            }
            catch (OperationCanceledException)
            {
            }

            result.TrySetResult(false);
        }
    }

    private bool HasCompletedWaitTask()
    {
        foreach (var task in _pendingWaitTasks.Values)
        {
            if (task.IsCompleted)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Single-threaded deterministic event loop for this check: drains every posted continuation
    /// and async worker before ever advancing the virtual clock.
    /// </summary>
    private async Task RunLoopAsync()
    {
        while (await _work.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (_work.Reader.TryRead(out var item))
            {
                if (item.Callback is { } cb)
                {
                    var prev = SynchronizationContext.Current;
                    SynchronizationContext.SetSynchronizationContext(_syncContext);
                    try
                    {
                        cb(item.State);
                    }
                    finally
                    {
                        SynchronizationContext.SetSynchronizationContext(prev);
                        Interlocked.Decrement(ref _queuedWorkItems);
                    }
                }
            }

            // FIFO queue is completely empty: advance virtual time step by step until work is posted or idle.
            while (!_stopPump.IsCancellationRequested && TryAdvanceClockOnce())
            {
                if (Volatile.Read(ref _queuedWorkItems) > 0)
                {
                    break;
                }
            }
        }
    }

    private bool TryAdvanceClockOnce()
    {
        lock (_pumpGate)
        {
            if (Volatile.Read(ref _queuedWorkItems) > 0
                || Volatile.Read(ref _threadsRunning) > 0
                || Volatile.Read(ref _syncWorkersRunning) > 0
                || Cloud.ActiveBackgroundWorkCount > 0
                || _callsInFlight > Cloud.WaitingReceiveCount
                || HasCompletedWaitTask())
            {
                return false;
            }

            DateTimeOffset? deadline;
            lock (_delayDeadlines)
            {
                deadline = _delayDeadlines.Count > 0 ? _delayDeadlines.Values.Min() : null;
            }

            if (Cloud.EarliestWaitingReceiveDeadline is { } receiveDeadline && (deadline is null || receiveDeadline < deadline))
            {
                deadline = receiveDeadline;
            }

            if (deadline is null)
            {
                return false;
            }

            var now = Time.GetUtcNow();
            if (deadline <= now)
            {
                return false;
            }

            if (((VirtualClock)Time).NextTimerDue is { } timerDue && timerDue < deadline)
            {
                deadline = timerDue > now ? timerDue : now;
            }

            Time.Advance(deadline.Value - now);
            if (deadline == now)
            {
                ((VirtualClock)Time).ForgetOverdue(now);
            }

            return true;
        }
    }

    /// <summary>Counts the threads running the check's code: those whose execution context carries it.</summary>
    private static void OnCurrentContextChanged(AsyncLocalValueChangedArgs<FidelityContext?> args)
    {
        if (ReferenceEquals(args.PreviousValue, args.CurrentValue))
        {
            return;
        }

        if (args.PreviousValue is { } left)
        {
            if (Interlocked.Decrement(ref left._threadsRunning) == 0)
            {
                left.WakeLoopIfWaiting();
            }
        }

        if (args.CurrentValue is { } entered)
        {
            Interlocked.Increment(ref entered._threadsRunning);
        }
    }

    /// <summary>Holds the clock until the matching <see cref="ExitCall"/>, unless the call blocks in a long poll.</summary>
    private void EnterCall()
    {
        lock (_pumpGate)
        {
            _callsInFlight++;
        }
    }

    private void ExitCall()
    {
        bool shouldWake;
        lock (_pumpGate)
        {
            _callsInFlight--;
            shouldWake = _callsInFlight <= Cloud.WaitingReceiveCount && HasTimeWaiters;
        }

        if (shouldWake)
        {
            WakeLoop();
        }
    }

    /// <summary>Charges a request its <see cref="RequestLatency"/>, under the gate so no step lands between.</summary>
    private void ChargeRequest()
    {
        lock (_pumpGate)
        {
            Time.Advance(RequestLatency);
        }
    }

    /// <summary><c>ctx.time_left()</c>: virtual time until the runner's budget for this check runs out.</summary>
    public TimeSpan TimeLeft()
    {
        var left = _budget - _clock.Elapsed;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary><c>ctx.time_left()</c> in seconds, as the Python checks use it.</summary>
    public double TimeLeftSeconds => TimeLeft().TotalSeconds;

    /// <summary>
    /// Runs <paramref name="call"/> and returns the AWS error it raised, or <see langword="null"/>
    /// when it succeeded: the equivalent of catching botocore's <c>ClientError</c> and reading
    /// <c>exc.response["Error"]</c>.
    /// </summary>
    public static async Task<AwsError?> CaptureError(Func<Task> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            await call();
            return null;
        }
        catch (AmazonServiceException ex)
        {
            return AwsError.From(ex);
        }
    }

    /// <summary>
    /// Like <see cref="CaptureError(Func{Task})"/>, also returning the response when the call succeeded.
    /// </summary>
    public static async Task<(T? Response, AwsError? Error)> Capture<T>(Func<Task<T>> call)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            return (await call(), null);
        }
        catch (AmazonServiceException ex)
        {
            return (null, AwsError.From(ex));
        }
    }

    public async ValueTask DisposeAsync()
    {
        for (var i = _cleanups.Count - 1; i >= 0; i--)
        {
            try
            {
                await _cleanups[i]();
            }
#pragma warning disable CA1031 // Cleanup failures never change a check's verdict, as in the runner.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }

        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        foreach (var client in _snsClients.Values)
        {
            client.Dispose();
        }

        foreach (var client in _eventsClients.Values)
        {
            client.Dispose();
        }

        foreach (var client in _dynamoClients.Values)
        {
            client.Dispose();
        }

        foreach (var client in _streamsClients.Values)
        {
            client.Dispose();
        }

        foreach (var client in _s3Clients.Values)
        {
            client.Dispose();
        }

        foreach (var client in _iamClients.Values)
        {
            client.Dispose();
        }

        foreach (var client in _stsClients.Values)
        {
            client.Dispose();
        }

        Cloud.HttpClient.Dispose();
        HttpEndpoints.Dispose();

        Volatile.Write(ref _disposed, 1);
        Cloud.OnWaitingReceiveChanged = null;
        Cloud.OnBackgroundWorkIdle = null;
        HttpEndpoints.Cloud = null;
        SynchronizationContext.SetSynchronizationContext(_previousSyncContext);
        await _stopPump.CancelAsync().ConfigureAwait(false);
        _stopPumpRegistration.Dispose();
        _work.Writer.TryComplete();
        if (_loop is { } loop)
        {
            await loop.ConfigureAwait(false);
        }

        _stopPump.Dispose();
        _handler.Dispose();
        _snsHandler.Dispose();
        _eventsHandler.Dispose();
        _dynamoHandler.Dispose();
        _streamsHandler.Dispose();
        _s3Handler.Dispose();
        _iamHandler.Dispose();
        _stsHandler.Dispose();
        _noTraceContext.Dispose();
    }

    /// <summary>
    /// The check's <see cref="FakeTimeProvider"/>, keeping track of when each of its timers falls due
    /// next, so the pump can stop the clock there. A timer that fires counts as activity: its callback
    /// may have woken the check.
    /// </summary>
    private sealed class VirtualClock(FidelityContext context, DateTimeOffset start) : FakeTimeProvider(start)
    {
        private readonly ConcurrentDictionary<TrackedTimer, byte> _scheduled = new();

        /// <summary>When the soonest scheduled timer falls due, if any is scheduled.</summary>
        public DateTimeOffset? NextTimerDue
        {
            get
            {
                var soonest = long.MaxValue;
                foreach (var timer in _scheduled.Keys)
                {
                    soonest = Math.Min(soonest, Volatile.Read(ref timer.DueTicks));
                }

                return soonest == long.MaxValue ? null : new DateTimeOffset(soonest, TimeSpan.Zero);
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new TrackedTimer(this, callback, state);
            timer.Schedule(() => timer.Inner = base.CreateTimer(static s => ((TrackedTimer)s!).Fire(), timer, dueTime, period), dueTime, period);
            return timer;
        }

        /// <summary>
        /// Stops tracking the timers that were due by <paramref name="now"/> but didn't fire when the
        /// clock was set to it: their due time is a guess that came out early (the clock moved while
        /// one was set), and the pump would otherwise keep stopping the clock there.
        /// </summary>
        public void ForgetOverdue(DateTimeOffset now)
        {
            foreach (var timer in _scheduled.Keys)
            {
                if (Volatile.Read(ref timer.DueTicks) <= now.UtcTicks)
                {
                    _scheduled.TryRemove(timer, out _);
                }
            }
        }

        private sealed class TrackedTimer(VirtualClock clock, TimerCallback callback, object? state) : ITimer
        {
            private readonly Lock _gate = new();
            private int _fired;
            private TimeSpan _period;
            public long DueTicks = long.MaxValue;
            public ITimer? Inner;

            /// <summary>
            /// Sets the inner timer through <paramref name="set"/>, then records when it falls due,
            /// read after it is set: the clock may move meanwhile (another request's latency), and a
            /// due time read before would come out early. A timer that fired meanwhile has recorded
            /// its own next due time.
            /// </summary>
            public void Schedule(Action set, TimeSpan dueTime, TimeSpan period)
            {
                int fired;
                lock (_gate)
                {
                    // Before the timer is set: it may fire as it is set.
                    _period = period;
                    fired = _fired;
                }

                set();
                lock (_gate)
                {
                    if (fired == _fired)
                    {
                        Set(dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetUtcNow() + dueTime);
                    }
                }
            }

            public void Fire()
            {
                lock (_gate)
                {
                    _fired++;
                    // The clock reads the time the timer fell due. A periodic timer fires again a
                    // period later.
                    Set(_period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : clock.GetUtcNow() + _period);
                }

                callback(state);
            }

            private void Set(DateTimeOffset? due)
            {
                Volatile.Write(ref DueTicks, due?.UtcTicks ?? long.MaxValue);
                if (due is null)
                {
                    clock._scheduled.TryRemove(this, out _);
                }
                else
                {
                    clock._scheduled[this] = 0;
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                var changed = false;
                Schedule(() => changed = Inner!.Change(dueTime, period), dueTime, period);
                return changed;
            }

            public void Dispose()
            {
                Inner?.Dispose();
                lock (_gate)
                {
                    Set(null);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }

        public FidelityContext Context => context;
    }

    /// <summary>
    /// Charges each request <see cref="RequestLatency"/> of virtual time, then hands it to the cloud
    /// on another thread-pool work item. The in-memory handler otherwise completes synchronously, so a
    /// receiver in a loop would never yield, and could drain a queue before concurrent receivers
    /// got a turn; against SQS every call is asynchronous I/O.
    /// </summary>
    private sealed class RequestLatencyHandler(FidelityContext context, AwsServiceType service)
        : DelegatingHandler(new InMemoryAwsHttpMessageHandler(context.Cloud, service))
    {
        public FidelityContext Context => context;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // An SDK call already counts as a call in flight; a raw HTTP request is one of its own.
            var call = !InSdkCall.Value;
            if (call)
            {
                context.EnterCall();
            }

            var concurrent = Interlocked.Increment(ref context._requestsInFlight) > 1
                || Volatile.Read(ref context._concurrentSections) > 0;

            // The check's token cancels its every request, a long poll blocked in the cloud included.
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, context.CancellationToken);
            cancellationToken = linked.Token;
            try
            {
                // Charged even when cancelled, so a loop that retries whatever fails until a deadline
                // on the clock still gets there.
                context.ChargeRequest();
                cancellationToken.ThrowIfCancellationRequested();
                if (concurrent)
                {
                    // Cooperative deterministic turn-taking on the check's FIFO scheduler: zero real-time sleep.
                    await context.YieldAsync(cancellationToken).ConfigureAwait(false);
                }

                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

                // A cancelled long poll answers what it has (nothing, as SQS would once its wait was
                // cut short); a cancelled check gets the cancellation instead.
                if (cancellationToken.IsCancellationRequested)
                {
                    response.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                return response;
            }
            finally
            {
                Interlocked.Decrement(ref context._requestsInFlight);
                if (call)
                {
                    context.ExitCall();
                }
            }
        }
    }

    /// <summary>
    /// The S3 Express session cache of a check's S3 clients: mints a session with CreateSession for each
    /// directory bucket and reuses it until a minute before it expires, on the check's virtual clock (the
    /// SDK's own cache reads the real one, so a check that waits out a session's five minutes would sign
    /// with an expired token, where botocore, on AWS's clock, mints a new one).
    /// </summary>
    private sealed class VirtualTimeS3ExpressSessions(TimeProvider time) : IS3ExpressCredentialProvider
    {
        private readonly Dictionary<string, Amazon.S3.Model.SessionCredentials> _sessions = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _gate = new(1, 1);

        public AmazonS3Client? Client { get; set; }

        public Amazon.S3.Model.SessionCredentials ResolveSessionCredentials(string bucketName) =>
            ResolveSessionCredentialsAsync(bucketName).GetAwaiter().GetResult();

        public async Task<Amazon.S3.Model.SessionCredentials> ResolveSessionCredentialsAsync(string bucketName, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var now = time.GetUtcNow().UtcDateTime;
                if (_sessions.TryGetValue(bucketName, out var cached) && cached.Expiration is { } expiration
                    && expiration.ToUniversalTime() - TimeSpan.FromMinutes(1) > now)
                {
                    return cached;
                }

                var session = await Client!.CreateSessionAsync(new Amazon.S3.Model.CreateSessionRequest { BucketName = bucketName }, cancellationToken).ConfigureAwait(false);
                _sessions[bucketName] = session.Credentials;
                return session.Credentials;
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Dispose() => _gate.Dispose();
    }

    /// <summary>An S3 client whose pipeline runs a hook on each request just before the signer.</summary>
    private sealed class BeforeSignS3Client(AWSCredentials credentials, AmazonS3Config config, Action<Amazon.Runtime.Internal.IRequest> beforeSign)
        : AmazonS3Client(credentials, config)
    {
        protected override void CustomizeRuntimePipeline(Amazon.Runtime.Internal.RuntimePipeline pipeline)
        {
            base.CustomizeRuntimePipeline(pipeline);
            pipeline.AddHandlerBefore<Amazon.Runtime.Internal.Signer>(new BeforeSignHandler(beforeSign));
        }
    }

    /// <summary>
    /// Counts each SDK call of a context's clients as a call in flight from the moment it is made to
    /// the moment it returns, so the clock holds while the SDK marshals, signs, retries and unmarshals
    /// as well as while the cloud serves the request: on a busy machine those can take tens of
    /// milliseconds, which the pump would otherwise turn into seconds. Also takes the backoff out of
    /// the retries of the clients <see cref="WithoutRetryBackoff"/> creates. Registered once with the
    /// SDK; other clients' calls pass straight through.
    /// </summary>
    private sealed class SdkCallCustomizer : Amazon.Runtime.Internal.IRuntimePipelineCustomizer
    {
        private static readonly Lazy<SdkCallCustomizer> Registration = new(() =>
        {
            var customizer = new SdkCallCustomizer();
            Amazon.Runtime.Internal.RuntimePipelineCustomizerRegistry.Instance.Register(customizer);
            return customizer;
        });

        public string UniqueName => "InMemoryAws.Tests:FidelityContext.SdkCalls";

        public static void EnsureRegistered() => _ = Registration.Value;

        public void Customize(Type type, Amazon.Runtime.Internal.RuntimePipeline pipeline)
        {
            if (ClientUnderConstruction is { } config
                && pipeline.EnumerateHandlers().OfType<Amazon.Runtime.Internal.RetryHandler>().FirstOrDefault() is { } retries)
            {
                // The policy the SDK chose, without its backoff. Any other policy is left as it is.
                RetryPolicy? policy = retries.RetryPolicy.GetType() switch
                {
                    var t when t == typeof(Amazon.S3.Internal.AmazonS3StandardRetryPolicy) => new NoBackoffS3RetryPolicy(config),
                    var t when t == typeof(Amazon.Runtime.Internal.StandardRetryPolicy) => new NoBackoffRetryPolicy(config),
                    _ => null,
                };
                if (policy is not null)
                {
                    pipeline.ReplaceHandler<Amazon.Runtime.Internal.RetryHandler>(new Amazon.Runtime.Internal.RetryHandler(policy));
                }
            }

            // Outermost, so the call counts from before marshalling to after unmarshalling.
            pipeline.AddHandler(new SdkCallHandler());
        }
    }

    /// <summary>
    /// The SDK's standard retry policy, retrying without backing off. The SDK backs off in real time
    /// (seconds, for a throttling error such as DynamoDB's <c>LimitExceededException</c>), while the call
    /// holds the virtual clock, so its backoff never took virtual time: on that clock a retry is
    /// immediate, as it is against AWS next to the minutes a GSI build or a table change takes. A
    /// backoff on the virtual clock would outlast the cloud's shortened transitions, and a retry could
    /// succeed where AWS's fails.
    /// </summary>
    private sealed class NoBackoffRetryPolicy(IClientConfig config) : Amazon.Runtime.Internal.StandardRetryPolicy(config)
    {
        public override void WaitBeforeRetry(IExecutionContext executionContext)
        {
        }

        public override Task WaitBeforeRetryAsync(IExecutionContext executionContext) => Task.CompletedTask;
    }

    /// <summary>
    /// S3's standard retry policy (which also follows a bucket's region), retrying without backing off as
    /// <see cref="NoBackoffRetryPolicy"/> does, and never asking AWS itself where a bucket is.
    /// </summary>
    private sealed class NoBackoffS3RetryPolicy(IClientConfig config) : Amazon.S3.Internal.AmazonS3StandardRetryPolicy(config)
    {
        public override void WaitBeforeRetry(IExecutionContext executionContext)
        {
        }

        public override Task WaitBeforeRetryAsync(IExecutionContext executionContext) => Task.CompletedTask;

        /// <summary>
        /// For an S3 400 that names no other region (<c>InvalidArgument</c>, say), the SDK looks the
        /// bucket's region up with a HEAD to <c>http://{bucket}.s3.amazonaws.com</c>, sent through
        /// <c>WebRequest</c> rather than the client's <c>HttpClientFactory</c>: from a check, a real request to
        /// AWS, which took a couple of hundred milliseconds a refusal and could have redirected the retry to
        /// wherever a same-named bucket lives there. The cloud names a bucket's other region on the refusal
        /// itself (<c>AuthorizationHeaderMalformed</c>, <c>x-amz-bucket-region</c>), so the lookup could only
        /// find the region the request went to; such a refusal is decided as the standard policy decides it.
        /// </summary>
        public override Task<bool> RetryForExceptionAsync(IExecutionContext executionContext, Exception exception)
        {
            if (RetryForExceptionSync(executionContext, exception) is { } decided)
            {
                return Task.FromResult(decided);
            }

            return NamesAnotherRegion(executionContext, exception)
                ? base.RetryForExceptionAsync(executionContext, exception)
                : Task.FromResult(base.RetryForException(executionContext, exception));
        }

        private static bool NamesAnotherRegion(IExecutionContext executionContext, Exception exception)
        {
            if (exception is not AmazonS3Exception refusal)
            {
                return false;
            }

            // The cloud refuses a request signed for another region with exactly this code.
            if (string.Equals(refusal.ErrorCode, "AuthorizationHeaderMalformed", StringComparison.Ordinal))
            {
                return true;
            }

            var requested = Amazon.S3.Util.AmazonS3Uri.TryParseAmazonS3Uri(executionContext.RequestContext.Request.Endpoint, out var uri)
                ? uri.Region?.SystemName
                : null;
            return refusal.InnerException is Amazon.Runtime.Internal.HttpErrorResponseException { Response: { } response }
                && response.IsHeaderPresent("x-amz-bucket-region")
                && !string.Equals(response.GetHeaderValue("x-amz-bucket-region"), requested, StringComparison.Ordinal);
        }
    }

    private sealed class SdkCallHandler : Amazon.Runtime.Internal.PipelineHandler
    {
        public override void InvokeSync(IExecutionContext executionContext)
        {
            if (Context(executionContext) is not { } context)
            {
                base.InvokeSync(executionContext);
                return;
            }

            context.EnterCall();
            var outer = InSdkCall.Value;
            InSdkCall.Value = true;
            try
            {
                base.InvokeSync(executionContext);
            }
            finally
            {
                InSdkCall.Value = outer;
                context.ExitCall();
            }
        }

        public override Task<T> InvokeAsync<T>(IExecutionContext executionContext) =>
            Context(executionContext) is { } context ? InvokeCountedAsync<T>(context, executionContext) : base.InvokeAsync<T>(executionContext);

        private async Task<T> InvokeCountedAsync<T>(FidelityContext context, IExecutionContext executionContext)
            where T : Amazon.Runtime.AmazonWebServiceResponse, new()
        {
            context.EnterCall();
            InSdkCall.Value = true;
            try
            {
                return await base.InvokeAsync<T>(executionContext);
            }
            finally
            {
                context.ExitCall();
            }
        }

        private static FidelityContext? Context(IExecutionContext executionContext) =>
            (executionContext.RequestContext.ClientConfig.HttpClientFactory as VirtualTimeHttpClientFactory)?.Context;
    }

    private sealed class BeforeSignHandler(Action<Amazon.Runtime.Internal.IRequest> beforeSign) : Amazon.Runtime.Internal.PipelineHandler
    {
        public override void InvokeSync(IExecutionContext executionContext)
        {
            beforeSign(executionContext.RequestContext.Request);
            base.InvokeSync(executionContext);
        }

        public override Task<T> InvokeAsync<T>(IExecutionContext executionContext)
        {
            beforeSign(executionContext.RequestContext.Request);
            return base.InvokeAsync<T>(executionContext);
        }
    }

    private sealed class BeforeSendHandler(Func<HttpRequestMessage, Task> beforeSend, Func<HttpResponseMessage, Task>? afterReceive) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await beforeSend(request);
            var response = await base.SendAsync(request, cancellationToken);
            if (afterReceive is not null)
            {
                await response.Content.LoadIntoBufferAsync(cancellationToken);
                await afterReceive(response);
            }

            return response;
        }
    }

    private sealed class BeforeSendHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);

        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => false;
    }

    private sealed class VirtualTimeHttpClientFactory(RequestLatencyHandler handler) : HttpClientFactory
    {
        public FidelityContext Context => handler.Context;

        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);

        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => false;
    }
}

/// <summary>What botocore puts in <c>ClientError.response["Error"]</c>: the wire error code and message.</summary>
public sealed record AwsError(string? Code, string? Message, System.Net.HttpStatusCode StatusCode, AmazonServiceException Exception)
{
    /// <summary>
    /// The error botocore would report for <paramref name="ex"/>. When an error response carries no
    /// AWS error code (say, a front end's HTML page for HTTP 413), botocore reports the HTTP status
    /// code as the code (<c>str(status_code)</c> in its parsers); the .NET SDK leaves it empty.
    /// </summary>
    public static AwsError From(AmazonServiceException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var code = string.IsNullOrEmpty(ex.ErrorCode) && ex.StatusCode != 0
            ? ((int)ex.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : ex.ErrorCode;
        return new AwsError(code, ex.Message, ex.StatusCode, ex);
    }

    public override string ToString() => $"({Code}, {Message})";
}

/// <summary>A Python <c>assert</c> in a translated check failed.</summary>
public sealed class FidelityAssertionException : Exception
{
    public FidelityAssertionException() { }

    public FidelityAssertionException(string message) : base(message) { }

    public FidelityAssertionException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// The Python <c>assert condition, message</c> statement. Import with
/// <c>using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;</c>.
/// </summary>
public static class FidelityAssert
{
    /// <summary><c>assert condition, message</c>.</summary>
    public static void Ensure([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new FidelityAssertionException(message);
        }
    }

    /// <summary><c>raise AssertionError(message)</c>: <c>throw Fail("...")</c>.</summary>
    public static FidelityAssertionException Fail(string message) => new(message);
}
