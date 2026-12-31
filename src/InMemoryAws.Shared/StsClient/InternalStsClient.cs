using System.Net;
using InMemoryAws.Http;
using InMemoryAws.Iam;
using InMemoryAws.Sts.Model;

namespace InMemoryAws;

/// <summary>
/// STS, for one caller: who it is, and temporary credentials for it, for a role or for a federated user.
/// Operations it doesn't override (SAML, web identity, ...) answer <c>NotImplemented</c>.
/// </summary>
internal sealed class InternalStsClient : StsClientBase
{
    private const int DefaultRoleDuration = 3600;
    private const int DefaultSessionDuration = 43200;
    private const int MaxChainedDuration = 3600;
    private const int MaxSessionTags = 50;
    private const int MaxScopeDowns = 3;

    private readonly InMemoryAwsCloud _cloud;
    private readonly IamStore _store;
    private readonly AwsCaller _caller;
    private readonly IamAuthorizer _authorizer;

    public InternalStsClient(InMemoryAwsCloud cloud, AwsCaller caller)
    {
        _cloud = cloud;
        _store = cloud.Iam;
        _caller = caller;
        _authorizer = new IamAuthorizer(cloud, caller);
    }

    /// <summary>Whether to ask what policies allow, to refuse the request or to record that it would be.</summary>
    private bool Enforces => _cloud.IamEnforcement != IamEnforcement.Off;

    /// <summary>Answers any caller, whatever its policies say.</summary>
    public override GetCallerIdentityResponse GetCallerIdentity(GetCallerIdentityRequest request) =>
        new() { Account = _caller.AccountId, Arn = _caller.Arn, UserId = _caller.UserId };

    public override GetAccessKeyInfoResponse GetAccessKeyInfo(GetAccessKeyInfoRequest request)
    {
        var id = request.AccessKeyId!;
        var account = IamIds.AccountOf(id) ?? throw Validation("Access key ID is not valid.");
        lock (_store.Gate)
        {
            CheckNotDenied("GetAccessKeyInfo");
        }

        return new GetAccessKeyInfoResponse { Account = _store.Issued(id) ? _caller.AccountId : account };
    }

    /// <summary>
    /// No service the cloud emulates encodes its refusals (EC2 and a few others do), so there is never a
    /// message to decode.
    /// </summary>
    public override DecodeAuthorizationMessageResponse DecodeAuthorizationMessage(DecodeAuthorizationMessageRequest request)
    {
        lock (_store.Gate)
        {
            CheckNotDenied("DecodeAuthorizationMessage");
        }

        var bytes = StsAuthorizationMessage.Bytes(request.EncodedMessage!)
            .Select(b => ((sbyte)b).ToString(CultureInfo.InvariantCulture));
        throw new AwsServiceException($"Message is not valid: [{string.Join(", ", bytes)}]") { ErrorCode = "InvalidAuthorizationMessageException" };
    }

    public override GetSessionTokenResponse GetSessionToken(GetSessionTokenRequest request)
    {
        CheckLongTerm("GetSessionToken");
        CheckMfa(request.SerialNumber, request.TokenCode);
        var session = Issue(
            IamSessionKind.Session,
            _caller.Arn,
            _caller.UserId,
            _caller.Principal,
            _store.Now.AddSeconds(request.DurationSeconds ?? DefaultSessionDuration),
            new StsSessionScope(),
            request.MinimumSessionTokenSize);
        return new GetSessionTokenResponse
        {
            Credentials = Described(session),
            SessionTokenSize = session.Token.Length,
            SessionTokenUtilization = Utilization(session),
        };
    }

    public override GetFederationTokenResponse GetFederationToken(GetFederationTokenRequest request)
    {
        var tags = SessionTags(request.Tags);
        var arns = PolicyArns(request.PolicyArns);
        var packed = PackedSize([request.Policy], arns, tags);
        CheckLongTerm("GetFederationToken");
        if (request.Policy is { } policy)
        {
            IamPolicyValidation.CheckSession(policy, explainsEnd: false);
        }

        var arn = $"arn:aws:sts::{_caller.AccountId}:federated-user/{request.Name}";
        lock (_store.Gate)
        {
            if (Enforces && _authorizer.Refusal(Tagged(_authorizer.Request("sts:GetFederationToken", arn), tags, [])) is { } reason
                && _cloud.Refuses(_caller.Arn, "sts:GetFederationToken", arn, reason))
            {
                throw IamErrors.AccessDeniedWithDetails(
                    Unauthorized("sts:GetFederationToken", arn) + (IamAuthorizer.IsExplicit(reason) ? " with an explicit deny" : string.Empty));
            }

            var session = Issue(
                IamSessionKind.Federated,
                arn,
                $"{_caller.AccountId}:{request.Name}",
                _caller.Principal,
                _store.Now.AddSeconds(request.DurationSeconds ?? DefaultSessionDuration),
                // A federated user given no policy may do nothing.
                new StsSessionScope { Policies = Policies(request.Policy, arns) ?? [], Tags = tags, PackedSize = packed },
                request.MinimumSessionTokenSize);
            return new GetFederationTokenResponse
            {
                Credentials = Described(session),
                FederatedUser = new FederatedUser { Arn = arn, FederatedUserId = session.UserId },
                PackedPolicySize = Utilization(session),
                SessionTokenSize = session.Token.Length,
                SessionTokenUtilization = Utilization(session),
            };
        }
    }

    public override AssumeRoleResponse AssumeRole(AssumeRoleRequest request)
    {
        CheckRoleArn(request.RoleArn!);
        var requested = SessionTags(request.Tags);
        var arns = PolicyArns(request.PolicyArns);
        if (request.Policy is { Length: > 2048 } longPolicy)
        {
            throw Validation(AwsValidation.Envelope([StsValidation.Clause(longPolicy, "policy", "Member must have length less than or equal to 2048")]));
        }

        var packed = PackedSize([request.Policy], arns, requested);
        if (_caller.Session is { Kind: IamSessionKind.Federated }
            && Enforces && _cloud.Refuses(_caller.Arn, "sts:AssumeRole", request.RoleArn, "because roles may not be assumed by federated users"))
        {
            throw IamErrors.AccessDenied("Roles may not be assumed by federated users");
        }

        CheckProvidedContexts(request.ProvidedContexts);
        CheckMfa(request.SerialNumber, request.TokenCode);
        var (tags, transitive) = WithInherited(requested, request.TransitiveTagKeys ?? []);
        var carried = _caller.Session?.SourceIdentity;
        if (request.SourceIdentity is { } stated && carried is not null && stated != carried)
        {
            throw Validation("The source identity is already set for this assume role session");
        }

        var sourceIdentity = request.SourceIdentity ?? carried;
        lock (_store.Gate)
        {
            var role = _store.Roles.TryGetValue(IamStore.Key(request.RoleArn!.Substring(request.RoleArn.LastIndexOf('/') + 1)), out var held)
                && held.Arn == request.RoleArn
                ? held
                : null;
            var actions = new List<string> { "sts:AssumeRole" };
            if (tags.Count > 0 || transitive.Count > 0)
            {
                actions.Add("sts:TagSession");
            }

            if (sourceIdentity is not null)
            {
                actions.Add("sts:SetSourceIdentity");
            }

            // A role that isn't there can't be assumed, whatever the cloud enforces.
            foreach (var action in Enforces || role is null ? actions : [])
            {
                var asked = Tagged(_authorizer.Request(action, request.RoleArn), tags, transitive)
                    .Set("sts:RoleSessionName", request.RoleSessionName)
                    .Set("sts:ExternalId", request.ExternalId)
                    .Set("sts:SourceIdentity", sourceIdentity);
                foreach (var tag in role?.Tags ?? [])
                {
                    asked.Set("iam:ResourceTag/" + tag.Key, tag.Value).Set("aws:ResourceTag/" + tag.Key, tag.Value);
                }

                // STS doesn't tell a role that isn't there from one that doesn't trust the caller. When the
                // caller carries a source identity it doesn't state, the refusal of either of AssumeRole and
                // SetSourceIdentity names the other.
                var refused = Unauthorized(
                    (request.SourceIdentity is null && carried is not null, action) switch
                    {
                        (true, "sts:AssumeRole") => "sts:SetSourceIdentity",
                        (true, "sts:SetSourceIdentity") => "sts:AssumeRole",
                        _ => action,
                    },
                    request.RoleArn!);
                var grant = IamGrant.None;
                var trusted = role is not null
                    && _store.Principals.Evaluated(role.TrustPolicy).EvaluateAsResource(asked, out grant) == IamDecision.Allowed;

                // Its own policies must allow it when the trust policy names only the account, and must not
                // deny it when that names the caller.
                var refusal = trusted ? _authorizer.Refusal(asked, grant) : "because the role's trust policy doesn't allow it";
                if (refusal is not null && (role is null || _cloud.Refuses(_caller.Arn, action, request.RoleArn, refusal)))
                {
                    // STS points a user at the details of what its own policies refuse, but neither a role's session
                    // nor a caller only the trust policy refuses.
                    throw _caller.Session is { Kind: IamSessionKind.AssumedRole } || _authorizer.Refusal(asked, IamGrant.None) is null
                        ? IamErrors.AccessDenied(refused)
                        : IamErrors.AccessDeniedWithDetails(refused);
                }
            }

            // One of the role's own tags may be named too, though that doesn't make it a session tag.
            if (!(request.TransitiveTagKeys ?? []).TrueForAll(key =>
                requested.ContainsKey(key) || role!.Tags.Exists(tag => string.Equals(tag.Key, key, StringComparison.OrdinalIgnoreCase))))
            {
                throw InvalidParameterValue("The specified transitive tag key must be included in the requested tags.");
            }

            if (request.Policy is { } policy)
            {
                IamPolicyValidation.CheckSession(policy);
            }

            var duration = request.DurationSeconds ?? DefaultRoleDuration;
            if (duration > role!.MaxSessionDuration)
            {
                throw Validation("The requested DurationSeconds exceeds the MaxSessionDuration set for this role.");
            }

            if (_caller.Session is { Kind: IamSessionKind.AssumedRole } && duration > MaxChainedDuration)
            {
                throw Validation("The requested DurationSeconds exceeds the 1 hour session limit for roles assumed by role chaining.");
            }

            var session = Issue(
                IamSessionKind.AssumedRole,
                $"arn:aws:sts::{_caller.AccountId}:assumed-role/{role.Name}/{request.RoleSessionName}",
                $"{role.Id}:{request.RoleSessionName}",
                role,
                _store.Now.AddSeconds(duration),
                new StsSessionScope
                {
                    Policies = Policies(request.Policy, arns),
                    Tags = tags,
                    TransitiveTagKeys = transitive,
                    SourceIdentity = sourceIdentity,
                    PackedSize = packed,
                },
                request.MinimumSessionTokenSize);
            return new AssumeRoleResponse
            {
                Credentials = Described(session),
                AssumedRoleUser = new AssumedRoleUser { Arn = session.Arn, AssumedRoleId = session.UserId },
                PackedPolicySize = Utilization(session),
                SourceIdentity = sourceIdentity,
                SessionTokenSize = session.Token.Length,
                SessionTokenUtilization = Utilization(session),
            };
        }
    }

    /// <summary>The calling session again, with one more policy that caps it, or a sooner end.</summary>
    public override GetScopedCredentialsResponse GetScopedCredentials(GetScopedCredentialsRequest request)
    {
        if (request.Policy is null && request.DurationSeconds is null)
        {
            throw Validation("At least one of the Policy or DurationSeconds parameters must be specified.");
        }

        if (request.Policy is { } policy)
        {
            IamPolicyValidation.CheckSession(policy);
        }

        if (_caller.Session is not { } session)
        {
            throw new AwsServiceException(
                "GetScopedCredentials can only be called with temporary security credentials, not with IAM user credentials or root credentials.")
            {
                ErrorCode = "InvalidSubjectCredentials",
            };
        }

        if (session.Kind == IamSessionKind.Federated)
        {
            throw NotWithSession("GetScopedCredentials");
        }

        if (request.Policy is not null && session.ScopeDowns.Count >= MaxScopeDowns)
        {
            throw Validation("Credentials have reached the maximum scope down limit and cannot be scoped down further.");
        }

        var now = _store.Now;
        var remaining = (int)(session.Expiration - now).TotalSeconds;
        if (request.DurationSeconds > remaining)
        {
            throw new AwsServiceException(
                "The requested DurationSeconds exceeds the remaining lifetime of the calling session. " +
                $"Remaining session lifetime is {remaining.ToString(CultureInfo.InvariantCulture)} seconds.")
            {
                ErrorCode = "InsufficientSessionLifetime",
            };
        }

        IReadOnlyList<IamPolicyDocument> scopeDowns =
            request.Policy is null ? session.ScopeDowns : [.. session.ScopeDowns, IamPolicyDocument.Parse(request.Policy)];
        var scoped = Issue(
            session.Kind,
            session.Arn,
            session.UserId,
            session.Principal,
            request.DurationSeconds is { } duration ? now.AddSeconds(duration) : session.Expiration,
            new StsSessionScope
            {
                Policies = session.Policies,
                ScopeDowns = scopeDowns,
                Tags = session.Tags,
                TransitiveTagKeys = session.TransitiveTagKeys,
                SourceIdentity = session.SourceIdentity,
                Issued = session.Issued,
                PackedSize = PackedSize([.. (session.Policies ?? []).Concat(scopeDowns).Select(p => p?.Text)], [], session.Tags),
            },
            request.MinimumSessionTokenSize);
        return new GetScopedCredentialsResponse
        {
            Credentials = Described(scoped),
            SessionInfo = new ScopedSession { Arn = scoped.Arn, ScopedSessionId = scoped.UserId },
            ScopedPoliciesCount = scopeDowns.Count,
            SourceIdentity = scoped.SourceIdentity,
            SessionTokenSize = scoped.Token.Length,
            SessionTokenUtilization = Utilization(scoped),
        };
    }

    private string Unauthorized(string action, string resource) =>
        $"User: {_caller.Arn} is not authorized to perform: {action} on resource: {resource}";

    /// <summary>Refuses a caller whose policies deny an operation that needs no permission.</summary>
    private void CheckNotDenied(string operation)
    {
        var action = "sts:" + operation;
        if (Enforces && _authorizer.Refusal(_authorizer.Request(action, "*"), IamGrant.Role) is { } reason && IamAuthorizer.IsExplicit(reason)
            && _cloud.Refuses(_caller.Arn, action, "*", reason))
        {
            throw IamErrors.AccessDenied($"User: {_caller.Arn} is not authorized to perform: {action} {reason}");
        }
    }

    private void CheckLongTerm(string operation)
    {
        if (_caller.Session is not null)
        {
            throw NotWithSession(operation);
        }
    }

    /// <summary>The cloud holds no MFA device, so no code is ever right.</summary>
    private static void CheckMfa(string? serialNumber, string? tokenCode)
    {
        if (serialNumber is null && tokenCode is null)
        {
            return;
        }

        throw IamErrors.AccessDenied(serialNumber is null || tokenCode is null
            ? "MultiFactorAuthentication failed, must provide both MFA serial number and one time pass code."
            : "MultiFactorAuthentication failed, unable to validate MFA code.  Please verify your MFA serial number is valid and associated with this user.");
    }

    /// <summary>The cloud has no IAM Identity Center, whose assertions these are, so none is valid.</summary>
    private static void CheckProvidedContexts(List<ProvidedContext>? contexts)
    {
        if (contexts is not { Count: > 0 })
        {
            return;
        }

        throw contexts.TrueForAll(context => context.ProviderArn == "arn:aws:iam::aws:contextProvider/IdentityCenter")
            ? new AwsServiceException("Invalid context assertion.") { ErrorCode = "InvalidContextAssertion" }
            : Validation("Invalid ProviderArn.");
    }

    private static AwsServiceException NotWithSession(string operation) =>
        IamErrors.AccessDenied($"Cannot call {operation} with session credentials");

    private static AwsServiceException Validation(string message) => new(message) { ErrorCode = "ValidationError" };

    private static AwsServiceException InvalidParameterValue(string message) => new(message) { ErrorCode = "InvalidParameterValue" };

    private static void CheckRoleArn(string value)
    {
        const string prefix = "role/";
        if (!Arn.TryParse(value, out var arn) || arn.Service != "iam" || arn.Region.Length > 0 || !AwsAccountId.IsValid(arn.Account)
            || !arn.Resource.StartsWith(prefix, StringComparison.Ordinal) || arn.Resource.Length == prefix.Length)
        {
            throw Validation("Request ARN is invalid");
        }

        var name = arn.Resource.Substring(arn.Resource.LastIndexOf('/') + 1);
        if (name.Length is 0 or > 64 || !name.All(c => char.IsLetterOrDigit(c) || "_+=,.@-".Contains(c, StringComparison.Ordinal)))
        {
            throw Validation("Role ARN is invalid");
        }
    }

    private static Dictionary<string, string> SessionTags(List<Tag>? tags)
    {
        var held = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags ?? [])
        {
            if (held.ContainsKey(tag.Key!))
            {
                throw InvalidParameterValue("Duplicate tag keys found. Please note that Tag keys are case insensitive.");
            }

            held[tag.Key!] = tag.Value ?? string.Empty;
        }

        return held.Keys.Any(key => key.StartsWith("aws:", StringComparison.OrdinalIgnoreCase))
            ? throw InvalidParameterValue("Tag keys beginning with aws: are reserved for system use.")
            : held;
    }

    /// <summary>The session's tags and transitive keys, with those it inherits from the session assuming the role.</summary>
    private (Dictionary<string, string> Tags, List<string> Transitive) WithInherited(Dictionary<string, string> requested, List<string> transitive)
    {
        var tags = new Dictionary<string, string>(requested, StringComparer.OrdinalIgnoreCase);
        var keys = transitive.ToList();
        foreach (var key in _caller.Session?.TransitiveTagKeys ?? [])
        {
            if (requested.ContainsKey(key))
            {
                throw InvalidParameterValue(
                    "One of the specified transitive tag keys can't be set because it conflicts with a transitive tag key from the calling session.");
            }

            if (_caller.Session!.Tags.TryGetValue(key, out var value))
            {
                tags[key] = value;
            }

            if (!keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                keys.Add(key);
            }
        }

        foreach (var (member, count) in new[] { ("tags", tags.Count), ("transitiveTagKeys", keys.Count) })
        {
            if (count > MaxSessionTags)
            {
                throw Validation($"1 validation error detected: Value at '{member}' failed to satisfy constraint: Member must have length less than or equal to 50");
            }
        }

        return (tags, keys);
    }

    private static IamRequestContext Tagged(IamRequestContext request, Dictionary<string, string> tags, List<string> transitive)
    {
        foreach (var tag in tags)
        {
            request.Set("aws:RequestTag/" + tag.Key, tag.Value);
        }

        return request.Set("aws:TagKeys", tags.Keys).Set("sts:TransitiveTagKeys", transitive);
    }

    private static List<string> PolicyArns(List<PolicyDescriptorType>? policies)
    {
        var arns = (policies ?? []).Select(policy => policy.Arn ?? string.Empty).ToList();
        if (arns.Count > 10)
        {
            throw Validation("The limit of ARNs for the PolicyArns parameter was exceeded. 10 ARNs can be requested at most in an API request.");
        }

        if (arns.Find(arn => arn.Length - arn.LastIndexOf('/') - 1 > 128) is { } tooLong)
        {
            throw Validation($"PolicyDescriptorType(arn={tooLong}) is not a valid ARN");
        }

        return arns.TrueForAll(IsManagedPolicyArn)
            ? arns
            : throw Validation("At least one ARN in the request is not an IAM Managed Policy ARN.");
    }

    private static bool IsManagedPolicyArn(string value) =>
        Arn.TryParse(value, out var arn) && arn.Service == "iam" && arn.Region.Length == 0
        && (arn.Account == "aws" || AwsAccountId.IsValid(arn.Account))
        && arn.Resource.StartsWith("policy/", StringComparison.Ordinal)
        && arn.Resource[arn.Resource.Length - 1] != '/';

    /// <summary>
    /// The policies that cap a session; null when it is given none. An AWS managed policy whose document the cloud
    /// doesn't have is a null among them.
    /// </summary>
    private List<IamPolicyDocument?>? Policies(string? inline, List<string> arns)
    {
        if (inline is null && arns.Count == 0)
        {
            return null;
        }

        var policies = inline is null ? new List<IamPolicyDocument?>() : [IamPolicyDocument.Parse(inline)];
        foreach (var arn in arns)
        {
            var policy = _store.FindPolicy(arn)
                ?? throw Validation("At least one Policy ARN in the PolicyArns parameter does not match an existing IAM Managed Policy ARN.");
            policies.Add(policy.Document);
        }

        return policies;
    }

    /// <summary>
    /// How many bytes a session's policies and tags take in its token, zero for none. AWS packs them in a
    /// format of its own that it doesn't publish; this counts their text, in base64, with a few bytes around each.
    /// </summary>
    private static int PackedSize(IReadOnlyList<string?> policies, List<string> arns, IReadOnlyDictionary<string, string> tags)
    {
        var content = policies.Concat(arns).Where(text => text is not null).Sum(text => Encoding.UTF8.GetByteCount(text!) + 5)
            + tags.Sum(tag => Encoding.UTF8.GetByteCount(tag.Key) + Encoding.UTF8.GetByteCount(tag.Value) + 11);
        if (content == 0)
        {
            return 0;
        }

        var size = (content + 17 + 2) / 3 * 4;
        return size <= MaxTokenSize
            ? size
            : throw new AwsServiceException(
                $"Serialized token too large for session. Token size of {size.ToString(CultureInfo.InvariantCulture)} bytes exceeds the maximum allowed limit of 4096 bytes.")
            {
                ErrorCode = "PackedPolicyTooLarge",
            };
    }

    /// <summary>
    /// How long a session's token is: as long as AWS's for a session with nothing in it, which grows with the
    /// session's name and source identity, and longer by what its policies and tags take.
    /// </summary>
    private static int TokenSize(IamSessionKind kind, string userId, StsSessionScope scope)
    {
        // What comes before the name, an account or role id and a colon, is ASCII.
        var name = Encoding.UTF8.GetByteCount(userId) - (userId.IndexOf(':', StringComparison.Ordinal) + 1);
        var content = kind switch
        {
            IamSessionKind.AssumedRole => 545 + name,
            IamSessionKind.Federated => 517 + name,
            _ => 498,
        };
        var identity = scope.SourceIdentity is { } source ? 25 + 4 * Encoding.UTF8.GetByteCount(source) : 0;
        return Math.Min(MaxTokenSize, (content + identity + 2) / 3 * 4 + scope.PackedSize);
    }

    private const int MaxTokenSize = 4096;

    private static int Utilization(IamSession session) => session.Token.Length * 100 / MaxTokenSize;

    private IamSession Issue(
        IamSessionKind kind, string arn, string userId, IamPrincipal? principal, DateTime expiration, StsSessionScope scope, int? minimumTokenSize)
    {
        lock (_store.Gate)
        {
            var session = new IamSession
            {
                Kind = kind,
                AccessKeyId = IamIds.NewAccessKeyId(IamIds.SessionKeyPrefix, _caller.AccountId),
                Secret = IamIds.NewSecret(),
                Token = IamIds.NewSessionToken(Math.Max(minimumTokenSize ?? 0, TokenSize(kind, userId, scope))),
                Issued = scope.Issued ?? _store.Now,
                Expiration = expiration,
                Arn = arn,
                UserId = userId,
                Principal = principal,
                Policies = scope.Policies,
                ScopeDowns = scope.ScopeDowns,
                Tags = scope.Tags,
                TransitiveTagKeys = scope.TransitiveTagKeys,
                SourceIdentity = scope.SourceIdentity,
            };
            _store.Add(session);
            return session;
        }
    }

    private static Credentials Described(IamSession session) => new()
    {
        AccessKeyId = session.AccessKeyId,
        SecretAccessKey = session.Secret,
        SessionToken = session.Token,
        Expiration = session.Expiration,
    };

    /// <summary>What narrows a session being issued.</summary>
    private sealed class StsSessionScope
    {
        public IReadOnlyList<IamPolicyDocument?>? Policies { get; init; }

        public IReadOnlyList<IamPolicyDocument> ScopeDowns { get; init; } = [];

        public IReadOnlyDictionary<string, string> Tags { get; init; } = IamSession.NoTags;

        public IReadOnlyCollection<string> TransitiveTagKeys { get; init; } = [];

        public string? SourceIdentity { get; init; }

        public DateTime? Issued { get; init; }

        public int PackedSize { get; init; }
    }
}
