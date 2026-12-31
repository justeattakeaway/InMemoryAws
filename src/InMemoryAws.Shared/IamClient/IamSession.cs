namespace InMemoryAws.Iam;

/// <summary>How temporary credentials came to be, which decides who they act as.</summary>
internal enum IamSessionKind
{
    /// <summary><c>GetSessionToken</c>: the user, or the account's root, that asked.</summary>
    Session,

    /// <summary><c>AssumeRole</c>: a role under a session name.</summary>
    AssumedRole,

    /// <summary><c>GetFederationToken</c>: a federated user with part of the permissions of whoever asked.</summary>
    Federated,
}

/// <summary>Temporary credentials STS issued, and what they may do.</summary>
internal sealed class IamSession
{
    public required IamSessionKind Kind { get; init; }

    public required string AccessKeyId { get; init; }

    public required string Secret { get; init; }

    public required string Token { get; init; }

    public required DateTime Issued { get; init; }

    public required DateTime Expiration { get; init; }

    /// <summary>The ARN the session's requests are made as.</summary>
    public required string Arn { get; init; }

    /// <summary>The unique id the session's requests are made as (<c>AROA...:session</c>).</summary>
    public required string UserId { get; init; }

    /// <summary>The user or role whose policies the session draws on; <see langword="null"/> for the account's root.</summary>
    public required IamPrincipal? Principal { get; init; }

    /// <summary>
    /// The session policies, which cap what the principal's policies allow; <see langword="null"/> when the
    /// session was given none. One is null when it is an AWS managed policy whose document the cloud doesn't have.
    /// </summary>
    public IReadOnlyList<IamPolicyDocument?>? Policies { get; init; }

    /// <summary>The policies <c>GetScopedCredentials</c> added, each of which caps the session on its own.</summary>
    public IReadOnlyList<IamPolicyDocument> ScopeDowns { get; init; } = [];

    /// <summary>The session's tags, by key (whose case IAM ignores).</summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = NoTags;

    /// <summary>The keys of the tags that a role this session assumes inherits.</summary>
    public IReadOnlyCollection<string> TransitiveTagKeys { get; init; } = [];

    public string? SourceIdentity { get; init; }

    public static IReadOnlyDictionary<string, string> NoTags { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
