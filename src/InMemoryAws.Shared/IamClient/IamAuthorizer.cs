using InMemoryAws.Iam.Model;

namespace InMemoryAws.Iam;

/// <summary>
/// Whether a caller's policies let it make a request: those of its user or role (and the user's groups),
/// within its permissions boundary and its session policies.
/// </summary>
internal sealed class IamAuthorizer
{
    private readonly InMemoryAwsCloud _cloud;
    private readonly AwsCaller _caller;

    public IamAuthorizer(InMemoryAwsCloud cloud, AwsCaller caller)
    {
        _cloud = cloud;
        _caller = caller;
    }

    /// <summary>
    /// The request for <paramref name="action"/> on <paramref name="resource"/>, with the condition keys that
    /// come from the caller and from how the request was made.
    /// </summary>
    public IamRequestContext Request(string action, string resource)
    {
        var now = _cloud.Iam.Now;
        var session = _caller.Session;
        var role = _caller.Principal as IamRole;
        var request = new IamRequestContext(action, resource)
        {
            PrincipalAccount = _caller.AccountId,
            CallerNames = [_caller.Arn, _caller.UserId],
            RoleNames = role is null ? [] : [role.Arn, role.Id],
        }
            .Set("aws:userid", _caller.UserId)
            .Set("aws:username", _caller.User?.Name)
            .Set("aws:PrincipalAccount", _caller.AccountId)
            .Set("aws:PrincipalArn", role?.Arn ?? _caller.Arn)
            .Set("aws:PrincipalType", PrincipalType())
            .Set("aws:PrincipalIsAWSService", "false")
            .Set("aws:SourceIp", _caller.SourceIp.ToString())
            // The cloud stands in for AWS's HTTPS endpoints, even when its server listens on plain HTTP.
            .Set("aws:SecureTransport", "true")
            .Set("aws:ViaAWSService", "false")
            .Set("aws:CurrentTime", Iso(now))
            .Set("aws:EpochTime", new DateTimeOffset(now).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
            .Set("aws:RequestedRegion", _caller.Region);
        if (session is not null)
        {
            request
                .Set("aws:TokenIssueTime", Iso(session.Issued))
                .Set("aws:MultiFactorAuthPresent", "false")
                .Set("aws:SourceIdentity", session.SourceIdentity);
        }

        foreach (var tag in PrincipalTags())
        {
            request.Set("aws:PrincipalTag/" + tag.Key, tag.Value);
        }

        return request;
    }

    /// <summary>
    /// Why the caller may not make the request, as the end of AWS's refusal (<c>because no identity-based
    /// policy allows the iam:GetUser action</c>); <see langword="null"/> when it may.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="grant">Whom a policy on the resource already admits, so that the caller's own policies need only not deny.</param>
    public string? Refusal(IamRequestContext request, IamGrant grant = IamGrant.None)
    {
        if (_caller.Principal is not { } principal)
        {
            return Limited(SessionRefusal(request), grant);
        }

        var allowed = grant != IamGrant.None;
        var unknown = false;
        foreach (var (policy, arn) in PoliciesOf(principal))
        {
            switch (policy?.Evaluate(request))
            {
                case IamDecision.Denied:
                    return arn is null
                        ? "with an explicit deny in an identity-based policy"
                        : $"with an explicit deny in an identity-based policy: {arn}";
                case IamDecision.Allowed:
                    allowed = true;
                    break;
                case null:
                    unknown = true;
                    break;
            }
        }

        var scoped = SessionRefusal(request);
        if (scoped is not null && IsExplicit(scoped))
        {
            return scoped;
        }

        var bounded = principal.PermissionsBoundary is { } boundary && _cloud.Iam.FindPolicy(boundary)?.Document is { } cap
            ? cap.Evaluate(request)
            : IamDecision.Allowed;
        if (bounded == IamDecision.Denied)
        {
            return $"with an explicit deny in a permissions boundary: {principal.PermissionsBoundary}";
        }

        // A policy AWS publishes whose document the cloud doesn't have might allow it, so it isn't refused.
        if (!allowed && !unknown)
        {
            return $"because no identity-based policy allows the {request.Action} action";
        }

        return Limited(scoped ?? (bounded == IamDecision.Allowed ? null : $"because no permissions boundary allows the {request.Action} action"), grant);
    }

    /// <summary>
    /// As <see cref="Refusal"/>, for a resource of another account. Both accounts must then allow the request: the
    /// caller's own policies, even when the resource's policy names the caller, and the resource's policy, even for
    /// the root user.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="admitted">Whether the resource's policy allows it.</param>
    public string? CrossAccountRefusal(IamRequestContext request, bool admitted) =>
        Refusal(request) ?? (admitted ? null : $"because no resource-based policy allows the {request.Action} action");

    /// <summary>A cap that allows nothing doesn't refuse what a policy on the resource grants the caller by name.</summary>
    private static string? Limited(string? refusal, IamGrant grant) =>
        refusal is not null && grant == IamGrant.Caller && !IsExplicit(refusal) ? null : refusal;

    /// <summary>Whether a <see cref="Refusal"/> comes of a statement that denies the request, not of the lack of one that allows it.</summary>
    public static bool IsExplicit(string refusal) => refusal.StartsWith("with ", StringComparison.Ordinal);

    /// <summary>Why the caller's session policies refuse the request: together, and then each policy the session was scoped down with.</summary>
    private string? SessionRefusal(IamRequestContext request)
    {
        if (_caller.Session is not { } session)
        {
            return null;
        }

        var decisions = session.ScopeDowns.Select(policy => policy.Evaluate(request)).ToList();
        if (session.Policies is { } policies)
        {
            var decision = IamPolicyDocument.Evaluate(policies.OfType<IamPolicyDocument>(), request);

            // As for an identity's policies: one whose document the cloud doesn't have might allow it.
            decisions.Add(decision == IamDecision.NotStated && policies.Contains(null) ? IamDecision.Allowed : decision);
        }

        return decisions.Contains(IamDecision.Denied) ? "with an explicit deny in a session policy"
            : decisions.Contains(IamDecision.NotStated) ? $"because no session policy allows the {request.Action} action"
            : null;
    }

    /// <summary>The identity's policies, its groups' included, each with its ARN if it is a managed one.</summary>
    private IEnumerable<(IamPolicyDocument? Policy, string? Arn)> PoliciesOf(IamPrincipal principal)
    {
        var identities = new List<IamIdentity> { principal };
        if (principal is IamUser user)
        {
            foreach (var name in user.Groups)
            {
                if (_cloud.Iam.Groups.TryGetValue(name, out var group))
                {
                    identities.Add(group);
                }
            }
        }

        foreach (var identity in identities)
        {
            foreach (var inline in identity.InlinePolicies.Values)
            {
                yield return (inline.Document, null);
            }

            foreach (var arn in identity.AttachedPolicies)
            {
                yield return (_cloud.Iam.FindPolicy(arn)?.Document, arn);
            }
        }
    }

    /// <summary>The caller's tags: a session's own, then its role's or user's that it doesn't override.</summary>
    private Dictionary<string, string> PrincipalTags()
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in _caller.Principal?.Tags ?? Enumerable.Empty<Tag>())
        {
            tags[tag.Key!] = tag.Value ?? string.Empty;
        }

        foreach (var tag in _caller.Session?.Tags ?? IamSession.NoTags)
        {
            tags.Remove(tag.Key);
            tags[tag.Key] = tag.Value;
        }

        return tags;
    }

    private string PrincipalType() => _caller switch
    {
        { Session.Kind: IamSessionKind.AssumedRole } => "AssumedRole",
        { Session.Kind: IamSessionKind.Federated } => "FederatedUser",
        { Principal: IamUser } => "User",
        _ => "Account",
    };

    private static string Iso(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
