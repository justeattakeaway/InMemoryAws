using System.Net;
using InMemoryAws.Http;
using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

/// <summary>
/// IAM over the cloud's <see cref="IamStore"/>, for one request and its caller. Every operation expects
/// <see cref="IamStore.Gate"/> to be held (<see cref="IamWireProtocol"/> takes it), and checks what the caller
/// may do before it says whether what the request names is there, as IAM does.
/// </summary>
/// <remarks>Split by area: users, groups, roles, managed policies, the policies of identities, instance profiles, access keys and tags.</remarks>
internal sealed partial class InternalIamClient : IamClientBase
{
    private const int DefaultPageSize = 100;

    private readonly InMemoryAwsCloud _cloud;
    private readonly IamStore _store;
    private readonly AwsCaller _caller;
    private readonly IamAuthorizer _authorizer;
    private readonly ApiCall? _call;

    public InternalIamClient(InMemoryAwsCloud cloud, AwsCaller caller, ApiCall? call = null)
    {
        _call = call;
        _cloud = cloud;
        _store = cloud.Iam;
        _caller = caller;
        _authorizer = new IamAuthorizer(cloud, caller);
    }

    private string AccountId => _caller.AccountId;

    private string ArnOf(string kind, string path, string name) => $"arn:aws:iam::{AccountId}:{kind}{path}{name}";

    /// <summary>
    /// Refuses the request (if enforcement is <see cref="IamEnforcement.Strict"/>) unless the caller's policies allow <paramref name="action"/> on
    /// <paramref name="resource"/>, which the refusal calls <paramref name="label"/>.
    /// </summary>
    private void Authorize(string action, string resource, string? label = null, List<Tag>? resourceTags = null, Action<IamRequestContext>? describe = null)
    {
        _call?.Needs("iam:" + action, resource);
        if (_caller.Principal is null && _caller.Session is null)
        {
            return;
        }

        if (_caller.Session is { Kind: not IamSessionKind.AssumedRole }
            && _cloud.Refuses(_caller.Arn, "iam:" + action, resource, "because credentials from GetSessionToken and GetFederationToken can't call IAM", _call))
        {
            // Without MFA, credentials from GetSessionToken and GetFederationToken can't call IAM at all.
            throw new AwsServiceException("The security token included in the request is invalid")
            {
                ErrorCode = "InvalidClientTokenId",
                StatusCode = HttpStatusCode.Forbidden,
            };
        }

        // IAM is a global service, which policies see as us-east-1 wherever the request was signed for.
        var request = _authorizer.Request("iam:" + action, resource).Set("aws:RequestedRegion", "us-east-1");
        foreach (var tag in resourceTags ?? [])
        {
            request.Set("iam:ResourceTag/" + tag.Key, tag.Value).Set("aws:ResourceTag/" + tag.Key, tag.Value);
        }

        describe?.Invoke(request);
        if (_authorizer.Refusal(request) is { } reason && _cloud.Refuses(_caller.Arn, "iam:" + action, resource, reason, _call))
        {
            throw IamErrors.AccessDeniedWithDetails(
                $"User: {_caller.Arn} is not authorized to perform: iam:{action} on resource: {label ?? resource} {reason}");
        }
    }

    /// <summary>The condition keys of the tags a request writes.</summary>
    private static Action<IamRequestContext> Writes(List<Tag>? tags) => request =>
    {
        foreach (var tag in tags ?? [])
        {
            request.Set("aws:RequestTag/" + tag.Key, tag.Value);
        }

        request.Set("aws:TagKeys", (tags ?? []).Select(tag => tag.Key!));
    };

    /// <summary>The user a request names, once the caller is allowed to act on it.</summary>
    private IamUser User(string action, string name, Action<IamRequestContext>? describe = null, string? missing = null)
    {
        var user = _store.Users.TryGetValue(IamStore.Key(name), out var held) ? held : null;
        Authorize(action, user?.Arn ?? ArnOf("user", "/", name), $"user {name}", user?.Tags, describe);
        return user ?? throw IamErrors.NoSuchEntity(missing ?? $"The user with name {name} cannot be found.");
    }

    /// <summary>The user a request names, or the one making it when it names none.</summary>
    private IamUser UserOrCaller(string action, string? name) =>
        User(action, name ?? _caller.User?.Name ?? throw IamErrors.Validation("Must specify userName when calling with non-User credentials"));

    private IamGroup Group(string action, string name, Action<IamRequestContext>? describe = null, string? missing = null)
    {
        var group = _store.Groups.TryGetValue(IamStore.Key(name), out var held) ? held : null;
        Authorize(action, group?.Arn ?? ArnOf("group", "/", name), $"group {name}", describe: describe);
        return group ?? throw IamErrors.NoSuchEntity(missing ?? $"The group with name {name} cannot be found.");
    }

    private IamRole Role(string action, string name, Action<IamRequestContext>? describe = null)
    {
        var role = _store.Roles.TryGetValue(IamStore.Key(name), out var held) ? held : null;
        Authorize(action, role?.Arn ?? ArnOf("role", "/", name), $"role {name}", role?.Tags, describe);
        return role ?? throw IamErrors.NoSuchEntity($"The role with name {name} cannot be found.");
    }

    private const string InvalidMarker = "Invalid Marker.";

    /// <summary>One page of a listing, and the marker the next one starts from (null when this is the last).</summary>
    /// <param name="items">Everything there is to list, each with the key it is ordered by, in order.</param>
    /// <param name="marker">The request's marker.</param>
    /// <param name="maxItems">The request's page size.</param>
    /// <param name="scope">What is being listed, so that a marker of another listing is refused.</param>
    private static (List<T> Items, string? Marker) Page<T>(
        IEnumerable<KeyValuePair<string, T>> items, string? marker, int? maxItems, string scope, int defaultSize = DefaultPageSize)
    {
        var after = marker is null ? null : DecodeMarker(marker, scope);
        var size = maxItems ?? defaultSize;
        var page = new List<T>();
        string? last = null;
        foreach (var item in items)
        {
            if (after is not null && string.CompareOrdinal(item.Key, after) <= 0)
            {
                continue;
            }

            if (page.Count == size)
            {
                return (page, Convert.ToBase64String(Encoding.UTF8.GetBytes($"{scope}:{last}")));
            }

            page.Add(item.Value);
            last = item.Key;
        }

        return (page, null);
    }

    /// <summary>One page of a listing whose order is its own, not that of its keys.</summary>
    private static (List<T> Items, string? Marker) PageInOrder<T>(IReadOnlyList<T> items, string? marker, int? maxItems, string scope) =>
        Page(items.Select((item, index) => new KeyValuePair<string, T>(index.ToString("D8", CultureInfo.InvariantCulture), item)), marker, maxItems, scope);

    private static string DecodeMarker(string marker, string scope)
    {
        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(marker));
            if (text.StartsWith(scope + ":", StringComparison.Ordinal))
            {
                return text.Substring(scope.Length + 1);
            }
        }
        catch (FormatException)
        {
            // Refused below, as any marker that isn't this listing's.
        }

        throw IamErrors.Validation(InvalidMarker);
    }

    /// <summary>A policy document as IAM's responses carry it: percent-encoded.</summary>
    private static string Encoded(IamPolicyDocument document) => Encoded(document.Text);

    private static string Encoded(string document) => SigV4.UriEncode(document, keepSlash: false);

    private static AttachedPermissionsBoundary? Boundary(IamPrincipal principal) => principal.PermissionsBoundary is { } arn
        ? new AttachedPermissionsBoundary { PermissionsBoundaryType = "Policy", PermissionsBoundaryArn = arn }
        : null;

    /// <summary>Checks that a permissions boundary names a managed policy that can be one.</summary>
    private void CheckBoundary(string arn, string kind)
    {
        // Text that is no ARN at all is refused as when attaching a policy; an ARN of something else is not.
        CheckPolicyArn(arn, attaching: !Arn.TryParse(arn, out _));
        var policy = _store.FindPolicy(arn) ?? throw IamErrors.NoSuchEntity($"Scope ARN: {arn} does not exist or is not attachable.");
        CheckAttachable(policy, kind);
    }

    /// <summary>The path a request gives, or IAM's default, the root.</summary>
    private static string PathOf(string? path) => path ?? "/";

    private static void CheckQuota(int count, string quota, int limit)
    {
        if (count >= limit)
        {
            throw IamErrors.QuotaExceeded(quota, limit);
        }
    }
}
