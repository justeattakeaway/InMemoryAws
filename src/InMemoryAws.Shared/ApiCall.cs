using InMemoryAws.Http;

namespace InMemoryAws;

/// <summary>
/// One request to the cloud while it is served, for a cloud that tracks usage
/// (<see cref="InMemoryAwsCloud.UsageTrackingEnabled"/>; others make none): who made it and what IAM was asked about
/// it, until its wire protocol says how it ended (<see cref="Complete"/>).
/// </summary>
internal sealed class ApiCall
{
    /// <summary>The errors that say the caller may not do something, or isn't who it says.</summary>
    private static readonly HashSet<string> RefusalCodes = new(StringComparer.Ordinal)
    {
        // By policies: S3 and SQS, DynamoDB and EventBridge, SNS.
        "AccessDenied", "AccessDeniedException", "AuthorizationError",
        // By the credentials: IAM, STS, SQS and SNS; DynamoDB and EventBridge; S3.
        "InvalidClientTokenId", "MissingAuthenticationToken", "SignatureDoesNotMatch", "ExpiredToken",
        "UnrecognizedClientException", "InvalidSignatureException", "ExpiredTokenException",
        "InvalidAccessKeyId", "InvalidToken",
    };

    private readonly InMemoryAwsCloud _cloud;
    private readonly DateTimeOffset _started;
    private readonly List<ApiPermission> _permissions = [];
    private readonly HashSet<ApiPermission> _asked = [];
    private ApiAuthorization _authorization;
    private string? _reason;

    private ApiCall(InMemoryAwsCloud cloud)
    {
        _cloud = cloud;
        _started = cloud.TimeProvider.GetUtcNow();
    }

    /// <summary>The request about to be served; <see langword="null"/> when the cloud doesn't track usage.</summary>
    public static ApiCall? Begin(InMemoryAwsCloud cloud) => cloud.UsageTrackingEnabled ? new ApiCall(cloud) : null;

    /// <summary>The caller's ARN; until that is known, the access key the request is signed with.</summary>
    public string? Principal { get; set; }

    /// <summary>Notes that the request takes the permission to do <paramref name="action"/>, as IAM spells it, on <paramref name="resource"/>.</summary>
    public void Needs(string action, string resource)
    {
        var permission = new ApiPermission { Action = action, Resource = resource };
        if (_asked.Add(permission))
        {
            _permissions.Add(permission);
        }
    }

    /// <summary>Notes that IAM refuses the request, or would if it were enforced. The first reason is kept.</summary>
    public void Refused(string reason, bool enforced)
    {
        var authorization = enforced ? ApiAuthorization.Refused : ApiAuthorization.WouldBeRefused;
        if (authorization > _authorization)
        {
            _authorization = authorization;
            _reason = reason;
        }
    }

    /// <summary>Records the request, which failed with <paramref name="failure"/> unless that is null.</summary>
    /// <param name="service">The service's prefix (<see cref="AwsServiceName"/>).</param>
    /// <param name="operation">The operation's name.</param>
    /// <param name="failure">What the request was answered with, if not a response.</param>
    public void Complete(string service, string operation, Exception? failure)
    {
        var errorCode = failure switch
        {
            null => null,
            AwsServiceException { ErrorCode: { } code } => code,
            NotSupportedException => "UnknownOperationException",
            _ => "InternalFailure",
        };
        if (errorCode is not null && RefusalCodes.Contains(errorCode))
        {
            Refused(failure!.Message, enforced: true);
        }

        _cloud.UsageTracker.RecordOperation(new ApiOperation
        {
            Service = service,
            Action = operation,
            ResourceArn = _permissions.Select(permission => permission.Resource).FirstOrDefault(ApiPermission.IsOneResource),
            Timestamp = _started,
            Success = failure is null,
            ErrorCode = errorCode,
            Principal = Principal,
            Permissions = _permissions,
            Authorization = _authorization,
            AuthorizationReason = _reason,
        });
    }
}
