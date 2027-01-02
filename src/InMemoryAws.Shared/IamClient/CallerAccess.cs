using System.Net;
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
/// <para>
/// When the cloud tracks usage (<see cref="InMemoryAwsCloud.UsageTrackingEnabled"/>) the root user has one too, so
/// that a service says what the request needs. It refuses nothing (<see cref="IsRoot"/>), and the service must go on
/// to decide as if there were none.
/// </para>
/// <para>
/// A resource of another account is different (<see cref="Refusal"/>'s <c>owner</c>): the root user too is refused
/// what that resource's policy doesn't allow. So the root user always has one in a cloud served beside other accounts.
/// </para>
/// <para>
/// A service asks <see cref="Refusal"/> for each action and resource, and words the refusal its own way. It
/// needn't know how far the cloud enforces IAM (<see cref="InMemoryAwsCloud.IamEnforcement"/>), as that decides
/// here what is refused.
/// </para>
/// </remarks>
internal sealed class CallerAccess
{
    private readonly InMemoryAwsCloud _cloud;
    private readonly AwsSignedRequest? _request;
    private AwsCaller? _caller;

    private CallerAccess(InMemoryAwsCloud cloud, AwsSignedRequest request, ApiCall? call)
    {
        _cloud = cloud;
        _request = request;
        Call = call;
    }

    /// <summary>The access of a caller already identified.</summary>
    public CallerAccess(InMemoryAwsCloud cloud, AwsCaller caller, ApiCall? call = null)
    {
        _cloud = cloud;
        _caller = caller;
        Call = call;
        if (call is not null)
        {
            call.Principal = caller.Arn;
        }
    }

    /// <summary>The request as usage tracking records it; <see langword="null"/> when the cloud doesn't.</summary>
    public ApiCall? Call { get; }

    /// <summary>Whether the caller is the root user, whom this lets do anything in its own account.</summary>
    public bool IsRoot => _caller is { Principal: null, Session: null };

    /// <summary>Whether the request isn't signed at all. It is the root user's all the same, but for what an operation says of one that isn't.</summary>
    public bool IsAnonymous { get; private init; }

    /// <summary>Who is calling, once <see cref="Authenticate"/> has established it.</summary>
    public AwsCaller Caller => _caller ?? throw new InvalidOperationException("The request has not been authenticated.");

#if !ASPNETCORE
    /// <summary>The access of the request's caller, not yet authenticated; <see langword="null"/> for the root user, unless the cloud tracks usage.</summary>
    public static CallerAccess? Of(InMemoryAwsCloud cloud, HttpRequestMessage request, ReadOnlyMemory<byte> body)
    {
        var call = ApiCall.Begin(cloud);
        var key = SqsCaller.ExtractAccessKeyId(
                AwsRequestRegion.GetSingleOrJoinedHeader(request, "Authorization"),
                request.RequestUri is { IsAbsoluteUri: true } uri ? uri.Query : null);
        return key is not null && !ActsAsRoot(cloud, key, call)
                ? new CallerAccess(cloud, AwsSignedRequest.From(request, body), call)
                : OfRoot(cloud, call, anonymous: key is null);
    }
#else
    /// <summary>The access of the request's caller, not yet authenticated; <see langword="null"/> for the root user, unless the cloud tracks usage.</summary>
    public static CallerAccess? Of(InMemoryAwsCloud cloud, HttpContext context, ReadOnlyMemory<byte> body)
    {
        var call = ApiCall.Begin(cloud);
        var key = SqsCaller.ExtractAccessKeyId(context.Request.Headers.Authorization.ToString(), context.Request.QueryString.Value);
        return key is not null && !ActsAsRoot(cloud, key, call)
                ? new CallerAccess(cloud, AwsSignedRequest.From(context, body), call)
                : OfRoot(cloud, call, AwsSignedRequest.SourceOf(context), AwsRequestRegion.FromHttpContext(context), anonymous: key is null);
    }
#endif

    /// <summary>Whether a request signed with this key acts as the root user. One with a key that is refused doesn't, so that it is authenticated.</summary>
    private static bool ActsAsRoot(InMemoryAwsCloud cloud, string key, ApiCall? call) => !(cloud.HasIssuedCredentials && cloud.Iam.Issued(key)) && !AwsCallerResolver.Refuses(cloud, key, call);

    /// <summary>
    /// The root user's access, which is only there to tell <paramref name="call"/> what the request needs and to decide
    /// on other accounts' resources; <see langword="null"/> when there are neither.
    /// </summary>
    public static CallerAccess? OfRoot(InMemoryAwsCloud cloud, ApiCall? call, IPAddress? sourceIp = null, string? region = null, bool anonymous = false) =>
        call is null && cloud.Accounts is null
            ? null
            : new CallerAccess(cloud, AwsCaller.Root(cloud.CurrentAccountId, sourceIp ?? IPAddress.Loopback, region ?? cloud.CurrentRegion), call) { IsAnonymous = anonymous };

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
                var caller = AwsCallerResolver.Resolve(_cloud, _request!, call: Call);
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
    /// Why the caller is refused <paramref name="action"/> on <paramref name="resource"/>, as the end of AWS's refusal; <see langword="null"/> when it isn't.
    /// An explicit Deny in the resource's policy always refuses it; anything else only when enforcement is
    /// <see cref="IamEnforcement.Strict"/>.
    /// </summary>
    /// <param name="action">The action with its service prefix, as IAM spells it.</param>
    /// <param name="resource">The resource's ARN, or <c>*</c>.</param>
    /// <param name="resourcePolicy">The text of the policy the resource holds, if any.</param>
    /// <param name="describe">Adds the condition keys the service and the request give.</param>
    /// <param name="wording">How the refusal names the action, if not as IAM spells it.</param>
    /// <param name="owner">
    /// The cloud of the account that has the resource, if it may be another's. Both accounts must then allow the
    /// request. It is the caller's account that keeps a record of it.
    /// </param>
    public string? Refusal(
        string action, string resource, string? resourcePolicy = null, Action<IamRequestContext>? describe = null, string? wording = null, InMemoryAwsCloud? owner = null)
    {
        Call?.Needs(action, resource);
        owner ??= _cloud;
        var crossAccount = !ReferenceEquals(owner, _cloud);
        if (IsRoot && !crossAccount)
        {
            return null;
        }

        string? refusal;
        lock (_cloud.Iam.Gate)
        {
            var authorizer = new IamAuthorizer(_cloud, Caller);
            var request = authorizer.Request(wording ?? action, resource);
            if (crossAccount)
            {
                request.Set("aws:ResourceAccount", owner.CurrentAccountId);
            }

            describe?.Invoke(request);
            var grant = IamGrant.None;
            var decision = string.IsNullOrEmpty(resourcePolicy)
                ? IamDecision.NotStated
                : owner.Iam.Principals.Evaluated(resourcePolicy!).EvaluateAsResource(request, out grant);
            if (decision == IamDecision.Denied)
            {
                const string denied = "with an explicit deny in a resource-based policy";
                Call?.Refused(denied, enforced: true);
                return denied;
            }

            refusal = crossAccount
                ? authorizer.CrossAccountRefusal(request, decision == IamDecision.Allowed)
                : authorizer.Refusal(request, grant);
        }

        // Recorded outside the lock, as that reads the clock, on which a test's timers can run.
        return refusal is not null && _cloud.Refuses(Caller.Arn, action, resource, refusal, Call) ? refusal : null;
    }

    /// <summary>AWS's refusal in full, but for how it quotes the resource.</summary>
    public string Denied(string action, string resource, string reason) =>
        $"User: {Caller.Arn} is not authorized to perform: {action} on resource: {resource} {reason}";
}
