namespace InMemoryAws;

/// <summary>
/// What IAM refused in a cloud, or, at <see cref="IamEnforcement.Audit"/>, what the cloud let through that
/// <see cref="IamEnforcement.Strict"/> would refuse. Refusals of the same thing for the same reason are one entry,
/// which counts them.
/// </summary>
/// <remarks>
/// It holds <see cref="MaxEntries"/> entries at most, as every cloud keeps one and an entry can be of a single S3
/// object. A refusal that would need another is only counted (<see cref="DroppedCount"/>).
/// </remarks>
public sealed class IamAuditLog
{
    /// <summary>The most entries the log holds.</summary>
    public const int MaxEntries = 1000;

    private readonly object _gate = new();
    private readonly Dictionary<(string, string?, string?, string), int> _indexes = [];
    private readonly List<IamAuditEntry> _entries = [];
    private long _dropped;

    /// <summary>Gets the entries so far, in the order they were first seen.</summary>
    public IReadOnlyList<IamAuditEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>Gets how many refusals no entry counts, as the log was full when they came.</summary>
    public long DroppedCount
    {
        get
        {
            lock (_gate)
            {
                return _dropped;
            }
        }
    }

    /// <summary>Forgets every entry.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _indexes.Clear();
            _dropped = 0;
        }
    }

    internal void Record(string principal, string? action, string? resource, string reason, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_indexes.TryGetValue((principal, action, resource, reason), out var index))
            {
                _entries[index] = _entries[index] with { Count = _entries[index].Count + 1, LastSeen = now };
                return;
            }

            if (_entries.Count == MaxEntries)
            {
                _dropped++;
                return;
            }

            _indexes.Add((principal, action, resource, reason), _entries.Count);
            _entries.Add(new IamAuditEntry
            {
                Principal = principal,
                Action = action,
                Resource = resource,
                Reason = reason,
                Count = 1,
                FirstSeen = now,
                LastSeen = now,
            });
        }
    }
}

/// <summary>Something IAM refused, or that <see cref="IamEnforcement.Strict"/> would refuse.</summary>
public sealed record IamAuditEntry
{
    /// <summary>
    /// Gets who is refused: the ARN of a user or session, a service (<c>sns.amazonaws.com</c>), an access
    /// key id the cloud doesn't know, or the ARN a policy names that nobody has.
    /// </summary>
    public required string Principal { get; init; }

    /// <summary>Gets the action it may not do (<c>sqs:SendMessage</c>); <see langword="null"/> when the refusal is not of an action.</summary>
    public string? Action { get; init; }

    /// <summary>Gets the ARN of the resource, or <c>*</c>; <see langword="null"/> when the refusal is not about one.</summary>
    public string? Resource { get; init; }

    /// <summary>Gets why, as the end of a sentence (<c>because no identity-based policy allows the sqs:SendMessage action</c>).</summary>
    public required string Reason { get; init; }

    /// <summary>Gets how often it happened.</summary>
    public int Count { get; init; }

    /// <summary>Gets when it first happened, on the cloud's <see cref="InMemoryAwsCloud.TimeProvider"/>.</summary>
    public DateTimeOffset FirstSeen { get; init; }

    /// <summary>Gets when it last happened, on the cloud's <see cref="InMemoryAwsCloud.TimeProvider"/>.</summary>
    public DateTimeOffset LastSeen { get; init; }

    /// <summary>The entry as a sentence, as AWS words a refusal.</summary>
    public override string ToString() =>
        (Action, Resource) switch
        {
            (null, null) => $"{Principal} is refused {Reason}",
            (null, _) => $"{Principal} is refused on resource: {Resource} {Reason}",
            _ => $"{Principal} is not authorized to perform: {Action} on resource: {Resource ?? "*"} {Reason}",
        };
}
