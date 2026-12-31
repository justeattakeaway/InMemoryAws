using InMemoryAws.Http;
#if ASPNETCORE
using Microsoft.AspNetCore.Http;
#endif

namespace InMemoryAws.Iam;

/// <summary>
/// What the caller of one request may do, for a request signed with an access key the cloud issued. Every other
/// request is the account's root user's and has none (its client's <c>Access</c> is <see langword="null"/>), so
/// each service decides on it as it always has: only a resource policy's explicit Deny refuses it.
/// </summary>
/// <remarks>
/// A service asks <see cref="Refusal"/> for each action and resource, and words the refusal its own way. It
/// needn't know how far the cloud enforces IAM (<see cref="InMemoryAwsCloud.IamEnforcement"/>), as that decides
/// here what is refused.
/// </remarks>
internal sealed class CallerAccess
{
    private readonly InMemoryAwsCloud _cloud;
    private readonly AwsSignedRequest? _request;
    private AwsCaller? _caller;

    private CallerAccess(InMemoryAwsCloud cloud, AwsSignedRequest request)
    {
        _cloud = cloud;
        _request = request;
    }

    /// <summary>The access of a caller already identified.</summary>
    public CallerAccess(InMemoryAwsCloud cloud, AwsCaller caller)
    {
        _cloud = cloud;
        _caller = caller;
    }

    /// <summary>Who is calling, once <see cref="Authenticate"/> has established it.</summary>
    public AwsCaller Caller => _caller ?? throw new InvalidOperationException("The request has not been authenticated.");

#if !ASPNETCORE
    /// <summary>The access of the request's caller, not yet authenticated; <see langword="null"/> for the root user.</summary>
    public static CallerAccess? Of(InMemoryAwsCloud cloud, HttpRequestMessage request, ReadOnlyMemory<byte> body) =>
        LooksAtKeys(cloud)
        && SqsCaller.ExtractAccessKeyId(
            AwsRequestRegion.GetSingleOrJoinedHeader(request, "Authorization"),
            request.RequestUri is { IsAbsoluteUri: true } uri ? uri.Query : null) is { } key
        && !IsRoot(cloud, key)
            ? new CallerAccess(cloud, AwsSignedRequest.From(request, body))
            : null;
#else
    /// <summary>The access of the request's caller, not yet authenticated; <see langword="null"/> for the root user.</summary>
    public static CallerAccess? Of(InMemoryAwsCloud cloud, HttpContext context, ReadOnlyMemory<byte> body) =>
        LooksAtKeys(cloud)
        && SqsCaller.ExtractAccessKeyId(context.Request.Headers.Authorization.ToString(), context.Request.QueryString.Value) is { } key
        && !IsRoot(cloud, key)
            ? new CallerAccess(cloud, AwsSignedRequest.From(context, body))
            : null;
#endif

    /// <summary>Whether the key a request is signed with can matter: most clouds issue none, and enforce nothing.</summary>
    private static bool LooksAtKeys(InMemoryAwsCloud cloud) => cloud.HasIssuedCredentials || cloud.IamEnforcement != IamEnforcement.Off;

    /// <summary>Whether a request signed with this key acts as the root user. One with a key that is refused doesn't, so that it is authenticated.</summary>
    private static bool IsRoot(InMemoryAwsCloud cloud, string key) => !cloud.Iam.Issued(key) && !AwsCallerResolver.Refuses(cloud, key);

    /// <summary>
    /// Establishes who is calling, refusing credentials that are wrong or no longer work: in DynamoDB's and
    /// EventBridge's words when <paramref name="json"/>, else in those of the services that spoke Query.
    /// </summary>
    public void Authenticate(bool json = false)
    {
        try
        {
            if (_caller is null)
            {
                var caller = AwsCallerResolver.Resolve(_cloud, _request!);
                // Credentials written so that they can't be read must not make their owner the root user.
                _caller = caller is { Principal: null, Session: null } ? throw new AwsCredentialsException(AwsCredentialsFault.SignatureMismatch) : caller;
            }
        }
        catch (AwsCredentialsException refused) when (json)
        {
            throw refused.ForJson();
        }
    }

    /// <summary>
    /// Why the caller is refused <paramref name="action"/> (with its service prefix, cased as the refusal is to
    /// name it) on <paramref name="resource"/>, as the end of AWS's refusal; <see langword="null"/> when it isn't.
    /// An explicit Deny in the resource's policy always refuses it; anything else only when the cloud enforces IAM.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="resource">The resource's ARN, or <c>*</c>.</param>
    /// <param name="resourcePolicy">The text of the policy the resource holds, if any.</param>
    /// <param name="describe">Adds the condition keys the service and the request give.</param>
    public string? Refusal(string action, string resource, string? resourcePolicy = null, Action<IamRequestContext>? describe = null)
    {
        if (_cloud.IamEnforcement == IamEnforcement.Off && string.IsNullOrEmpty(resourcePolicy))
        {
            return null;
        }

        lock (_cloud.Iam.Gate)
        {
            var authorizer = new IamAuthorizer(_cloud, Caller);
            var request = authorizer.Request(action, resource);
            describe?.Invoke(request);
            var grant = IamGrant.None;
            if (!string.IsNullOrEmpty(resourcePolicy)
                && _cloud.Iam.Principals.Evaluated(resourcePolicy!).EvaluateAsResource(request, out grant) == IamDecision.Denied)
            {
                return "with an explicit deny in a resource-based policy";
            }

            return _cloud.IamEnforcement != IamEnforcement.Off
                && authorizer.Refusal(request, grant) is { } refusal
                && _cloud.Refuses(Caller.Arn, action, resource, refusal)
                    ? refusal
                    : null;
        }
    }

    /// <summary>AWS's refusal in full, but for how it quotes the resource.</summary>
    public string Denied(string action, string resource, string reason) =>
        $"User: {Caller.Arn} is not authorized to perform: {action} on resource: {resource} {reason}";
}
