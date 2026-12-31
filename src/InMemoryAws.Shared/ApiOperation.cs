namespace InMemoryAws;

/// <summary>
/// Represents a single API operation that was executed against the in-memory AWS cloud.
/// Used for tracking API usage to help identify required IAM policies.
/// </summary>
public sealed record ApiOperation
{
    /// <summary>
    /// Gets the AWS service name (e.g., "sqs" or "sns").
    /// </summary>
    public required string Service { get; init; }

    /// <summary>
    /// Gets the API action name (e.g., "SendMessage", "SendMessageBatch"). What IAM calls it can differ: see
    /// <see cref="Permissions"/>.
    /// </summary>
    public required string Action { get; init; }

    /// <summary>
    /// Gets the ARN of the resource accessed, if applicable.
    /// May be null for operations that don't target a specific resource (e.g., ListQueues), or that failed
    /// before it was looked up.
    /// </summary>
    public string? ResourceArn { get; init; }

    /// <summary>
    /// Gets the timestamp when the operation was executed.
    /// </summary>
    public DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// Gets whether the operation completed successfully.
    /// </summary>
    public bool Success { get; init; }

    /// <summary>Gets the code of the error the operation was answered with; <see langword="null"/> when it succeeded.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>
    /// Gets who made the request: the ARN of a user, a session or the account's root user, or, when its credentials
    /// were refused, its access key id. <see langword="null"/> for what the server's dashboard did.
    /// </summary>
    public string? Principal { get; init; }

    /// <summary>
    /// Gets the permissions the operation took, whether or not its caller had them. Empty for one that takes none
    /// (<c>sts:GetCallerIdentity</c>), or that failed before IAM was asked.
    /// </summary>
    public IReadOnlyList<ApiPermission> Permissions { get; init; } = [];

    /// <summary>Gets whether the caller was allowed to do it.</summary>
    public ApiAuthorization Authorization { get; init; }

    /// <summary>Gets why it was refused, or would be; <see langword="null"/> when it was allowed.</summary>
    public string? AuthorizationReason { get; init; }
}

/// <summary>What IAM made of an <see cref="ApiOperation"/>.</summary>
public enum ApiAuthorization
{
    /// <summary>The caller may do it.</summary>
    Allowed,

    /// <summary>It was let through, but <see cref="IamEnforcement.Strict"/> would refuse it.</summary>
    WouldBeRefused,

    /// <summary>It was refused.</summary>
    Refused,
}

/// <summary>An IAM action on a resource.</summary>
#pragma warning disable CA1711 // It is what IAM calls a permission.
public sealed record ApiPermission
#pragma warning restore CA1711
{
    /// <summary>Gets the action as IAM names it (<c>sqs:SendMessage</c>, which SendMessageBatch takes too).</summary>
    public required string Action { get; init; }

    /// <summary>Gets the ARN the action is on, which can have wildcards or be <c>*</c> for an action on no one resource.</summary>
    public required string Resource { get; init; }

    /// <summary>Whether an ARN names one resource, rather than all of a kind (<see cref="IsPrefix"/>, or with a wildcard).</summary>
    internal static bool IsOneResource(string resource) => !IsPrefix(resource) && resource is not [.., '*'];

    /// <summary>
    /// Whether an ARN stands for all it is the start of, as SQS and IAM write what a listing is on
    /// (<c>arn:aws:sqs:us-east-1:000000000000:</c>, <c>arn:aws:iam::000000000000:user/</c>). An S3 key may end so.
    /// </summary>
    internal static bool IsPrefix(string resource) =>
        resource is [.., ':']
        || (resource is [.., '/'] && !resource.StartsWith("arn:aws:s3:", StringComparison.Ordinal));
}
