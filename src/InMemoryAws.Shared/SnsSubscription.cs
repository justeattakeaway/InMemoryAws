using System.Text.Json.Nodes;

namespace InMemoryAws;

internal sealed class SnsSubscription
{
    private readonly string _endPoint = string.Empty;
    private string _filterPolicy = string.Empty;
    private long _deletedUntil;

    public required string SubscriptionArn { get; init; }

    /// <summary>The topic subscribed to. Its methods make every change to whether the subscription is in its fan-out.</summary>
    public required SnsTopicResource Topic { get; init; }

    public string TopicArn => Topic.Arn;

    /// <summary>
    /// The cloud of the account that subscribed, which may not be the topic's. The subscription is in that account's
    /// index, only that account reads and changes its attributes, and its dead-letter queue is that account's.
    /// </summary>
    public required InMemoryAwsCloud Owner { get; init; }

    public required string EndPoint
    {
        get => _endPoint;
        init
        {
            _endPoint = value;
            EndPointAccount = Arn.AccountOf(value);
        }
    }

    /// <summary>The account <see cref="EndPoint"/> names, when it is an ARN.</summary>
    public string? EndPointAccount { get; private init; }

    public required string Protocol { get; init; }
    public required bool Raw { get; set; }

    /// <summary>
    /// The subscription's filter policy JSON, or an empty string when the subscription has no
    /// filter. Assigning re-parses <see cref="ParsedFilterPolicy"/>; callers are expected to
    /// have validated the value first via <see cref="SnsFilterPolicy.Validate"/>.
    /// </summary>
    public required string FilterPolicy
    {
        get => _filterPolicy;
        set
        {
            _filterPolicy = value ?? string.Empty;
            ParsedFilterPolicy = SnsFilterPolicy.Parse(_filterPolicy);
            CompiledFilterPolicy = ParsedFilterPolicy is { } parsed ? JsonPatternMatcher.Compile(parsed) : null;
        }
    }

    /// <summary>
    /// Whether <see cref="FilterPolicy"/> is applied to the message attributes (the default)
    /// or to the JSON message body.
    /// </summary>
    public string FilterPolicyScope { get; set; } = SnsFilterPolicy.MessageAttributesScope;

    /// <summary>The redrive policy JSON (<c>{"deadLetterTargetArn": "..."}</c>), if configured.</summary>
    public string? RedrivePolicy { get; set; }

    /// <summary>The dead-letter queue ARN extracted from <see cref="RedrivePolicy"/>.</summary>
    public string? DeadLetterTargetArn { get; set; }

    /// <summary>The subscription-level HTTP/S delivery policy JSON, if configured.</summary>
    public string? DeliveryPolicy { get; set; }

    /// <summary>The <c>SubscriptionRoleArn</c> attribute, stored for read-back only.</summary>
    public string? SubscriptionRoleArn { get; set; }

    /// <summary>The <c>ReplayPolicy</c> attribute, if configured.</summary>
    public string? ReplayPolicy { get; set; }

    /// <summary>
    /// <c>ReplayStatus</c>: how far the replay <see cref="ReplayPolicy"/> asked for has got
    /// (<see cref="SnsReplayPolicy.Pending"/> or <see cref="SnsReplayPolicy.Completed"/>), or null
    /// without a replay policy.
    /// </summary>
    public string? ReplayStatus { get; set; }

    /// <summary>
    /// True until an HTTP/S or email endpoint, or the queue of an account that didn't subscribe it, confirms the
    /// subscription via <c>ConfirmSubscription</c> (or by visiting the <c>SubscribeURL</c> it was sent). Pending subscriptions don't take part in fan-out, so a
    /// caller can't point the cloud at an arbitrary URL and have it start posting there. Cleared only by
    /// <see cref="SnsTopicResource.Confirm"/>.
    /// </summary>
    public bool PendingConfirmation { get; set; }

    /// <summary>
    /// The token sent in the <c>SubscriptionConfirmation</c> message and expected back by <c>ConfirmSubscription</c>.
    /// <see cref="MarkDeleted"/> replaces it with the one the <c>UnsubscribeConfirmation</c> carries.
    /// </summary>
    public string ConfirmationToken { get; private set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Whether only the owners of the subscription and of the topic may unsubscribe it, rather than anyone who has its
    /// <c>UnsubscribeURL</c>: so when a queue's owner subscribed it, or when it was confirmed with
    /// <c>AuthenticateOnUnsubscribe</c>.
    /// </summary>
    public bool AuthenticateOnUnsubscribe { get; set; }

    /// <summary>
    /// Set once someone other than its owner has unsubscribed it: it is then <c>Deleted</c>, and receives nothing, but
    /// holds its endpoint's place on the topic until this time, unless the token it was sent restores it before.
    /// Changed under <see cref="SnsTopicResource.SubscriptionGate"/>, as <see cref="PendingConfirmation"/> is, and
    /// readable without it.
    /// </summary>
    public DateTimeOffset? DeletedUntil => Interlocked.Read(ref _deletedUntil) is > 0 and var ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    /// <summary>Whether it was <c>Deleted</c> so long ago that SNS has forgotten it.</summary>
    public bool IsForgotten => DeletedUntil is { } until && Topic.Cloud.TimeProvider.GetUtcNow() >= until;

    public void MarkDeleted(DateTimeOffset until)
    {
        ConfirmationToken = Guid.NewGuid().ToString("N");
        Interlocked.Exchange(ref _deletedUntil, until.UtcTicks);
    }

    public void MarkConfirmed(bool authenticateOnUnsubscribe)
    {
        PendingConfirmation = false;
        Interlocked.Exchange(ref _deletedUntil, 0);
        AuthenticateOnUnsubscribe = authenticateOnUnsubscribe;
    }

    internal JsonObject? ParsedFilterPolicy { get; private set; }

    internal JsonPatternMatcher.CompiledPattern? CompiledFilterPolicy { get; private set; }

    public bool IsSqs => string.Equals(Protocol, "sqs", StringComparison.OrdinalIgnoreCase);

    public bool IsHttp =>
        string.Equals(Protocol, "http", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Protocol, "https", StringComparison.OrdinalIgnoreCase);
}
