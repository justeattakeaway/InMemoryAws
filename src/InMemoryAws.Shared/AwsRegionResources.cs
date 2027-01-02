using System.Collections.Concurrent;

namespace InMemoryAws;

/// <summary>
/// The SQS, SNS, EventBridge and DynamoDB resources of one region. AWS resources are regional: a request is
/// served from the resources of the region it was made in, and same-named resources in two regions
/// are separate resources.
/// </summary>
/// <remarks>
/// Service collections are created lazily on first access so creating a cloud for a single service
/// (such as DynamoDB or SQS) does not allocate unused concurrent collections for every other service.
/// </remarks>
/// <param name="region">The region's name.</param>
/// <param name="dynamoDbGate">The cloud's DynamoDB lock, which every region's <see cref="DynamoDb"/> shares.</param>
internal sealed class AwsRegionResources(string region, object dynamoDbGate)
{
    private ConcurrentDictionary<string, SqsQueueResource>? _queues;
    private ConcurrentDictionary<string, SnsTopicResource>? _topics;
    private ConcurrentDictionary<string, SnsSubscription>? _subscriptions;
    private ConcurrentDictionary<string, SnsPlatformApplication>? _platformApplications;
    private SnsSmsAccount? _sms;
    private ConcurrentDictionary<string, EventBusResource>? _eventBuses;
    private ConcurrentDictionary<string, ArchiveResource>? _eventBridgeArchives;
    private ConcurrentDictionary<string, ReplayResource>? _eventBridgeReplays;
    private ConcurrentDictionary<string, EndpointResource>? _eventBridgeEndpoints;
    private ConcurrentDictionary<string, ConnectionResource>? _eventBridgeConnections;
    private ConcurrentDictionary<string, ApiDestinationResource>? _eventBridgeApiDestinations;
    private DynamoDb.DynamoDbStore? _dynamoDb;

    /// <summary>The region's name, e.g. <c>us-east-1</c>.</summary>
    public string Region { get; } = region;

    /// <summary>The region's SQS queues, keyed by queue name.</summary>
    public ConcurrentDictionary<string, SqsQueueResource> Queues =>
        Volatile.Read(ref _queues) ?? LazyInitializer.EnsureInitialized(ref _queues, static () => new ConcurrentDictionary<string, SqsQueueResource>())!;

    /// <summary>The region's SNS topics, keyed by topic name.</summary>
    public ConcurrentDictionary<string, SnsTopicResource> Topics =>
        Volatile.Read(ref _topics) ?? LazyInitializer.EnsureInitialized(ref _topics, static () => new ConcurrentDictionary<string, SnsTopicResource>())!;

    /// <summary>
    /// The subscriptions the account has to the region's SNS topics, its own and other accounts', keyed by
    /// subscription ARN: the index that resolves a subscription ARN. Each topic holds its own subscriptions and writes them here, under its gate, as
    /// they come and go; nothing else changes it.
    /// </summary>
    public ConcurrentDictionary<string, SnsSubscription> Subscriptions =>
        Volatile.Read(ref _subscriptions) ?? LazyInitializer.EnsureInitialized(ref _subscriptions, static () => new ConcurrentDictionary<string, SnsSubscription>())!;

    /// <summary>The region's SNS platform applications (mobile push), keyed by ARN; each holds its endpoints.</summary>
    public ConcurrentDictionary<string, SnsPlatformApplication> PlatformApplications =>
        Volatile.Read(ref _platformApplications) ?? LazyInitializer.EnsureInitialized(ref _platformApplications, static () => new ConcurrentDictionary<string, SnsPlatformApplication>())!;

    /// <summary>The region's SNS SMS settings: account attributes, opted-out numbers and the SMS sandbox.</summary>
    public SnsSmsAccount Sms =>
        Volatile.Read(ref _sms) ?? LazyInitializer.EnsureInitialized(ref _sms, static () => new SnsSmsAccount())!;

    /// <summary>The region's EventBridge event buses (each holding its own rules and targets), keyed by name.</summary>
    public ConcurrentDictionary<string, EventBusResource> EventBuses =>
        Volatile.Read(ref _eventBuses) ?? LazyInitializer.EnsureInitialized(ref _eventBuses, static () => new ConcurrentDictionary<string, EventBusResource>())!;

    /// <summary>The region's EventBridge archives, keyed by archive name.</summary>
    public ConcurrentDictionary<string, ArchiveResource> EventBridgeArchives =>
        Volatile.Read(ref _eventBridgeArchives) ?? LazyInitializer.EnsureInitialized(ref _eventBridgeArchives, static () => new ConcurrentDictionary<string, ArchiveResource>())!;

    /// <summary>The region's EventBridge replays (EventBridge keeps finished replays too), keyed by replay name.</summary>
    public ConcurrentDictionary<string, ReplayResource> EventBridgeReplays =>
        Volatile.Read(ref _eventBridgeReplays) ?? LazyInitializer.EnsureInitialized(ref _eventBridgeReplays, static () => new ConcurrentDictionary<string, ReplayResource>())!;

    /// <summary>The EventBridge global endpoints whose home region this is, keyed by endpoint name.</summary>
    public ConcurrentDictionary<string, EndpointResource> EventBridgeEndpoints =>
        Volatile.Read(ref _eventBridgeEndpoints) ?? LazyInitializer.EnsureInitialized(ref _eventBridgeEndpoints, static () => new ConcurrentDictionary<string, EndpointResource>())!;

    /// <summary>The region's EventBridge connections, keyed by connection name.</summary>
    public ConcurrentDictionary<string, ConnectionResource> EventBridgeConnections =>
        Volatile.Read(ref _eventBridgeConnections) ?? LazyInitializer.EnsureInitialized(ref _eventBridgeConnections, static () => new ConcurrentDictionary<string, ConnectionResource>())!;

    /// <summary>The region's EventBridge API destinations, keyed by name.</summary>
    public ConcurrentDictionary<string, ApiDestinationResource> EventBridgeApiDestinations =>
        Volatile.Read(ref _eventBridgeApiDestinations) ?? LazyInitializer.EnsureInitialized(ref _eventBridgeApiDestinations, static () => new ConcurrentDictionary<string, ApiDestinationResource>())!;

    /// <summary>The region's DynamoDB tables, streams and backups, behind the cloud's DynamoDB lock.</summary>
    public DynamoDb.DynamoDbStore DynamoDb =>
        Volatile.Read(ref _dynamoDb) ?? InitDynamoDb();

    private DynamoDb.DynamoDbStore InitDynamoDb() =>
        LazyInitializer.EnsureInitialized(ref _dynamoDb, () => new DynamoDb.DynamoDbStore(Region, dynamoDbGate))!;
}
