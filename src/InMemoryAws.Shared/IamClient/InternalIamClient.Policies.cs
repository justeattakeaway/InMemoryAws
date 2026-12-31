using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    private const int MaxManagedPolicySize = 6144;

    private const int MaxPolicyVersions = 5;

    public override CreatePolicyResponse CreatePolicy(CreatePolicyRequest request)
    {
        CheckManagedPolicy(request.PolicyDocument!);
        CheckTags(request.Tags, ofPrincipal: false);
        var path = PathOf(request.Path);
        var arn = ArnOf("policy", path, request.PolicyName!);
        Authorize("CreatePolicy", arn, $"policy {arn}", describe: Writes(request.Tags));
        var key = IamStore.Key(request.PolicyName!);
        if (_store.Policies.ContainsKey(key))
        {
            throw IamErrors.AlreadyExists($"A policy called {request.PolicyName} already exists. Duplicate names are not allowed.");
        }

        CheckQuota(_store.Policies.Count, "PoliciesPerAccount", 1500);
        var now = _store.Now;
        var policy = new IamManagedPolicy
        {
            Name = request.PolicyName!,
            Path = path,
            Id = IamIds.NewPolicyId(),
            Arn = arn,
            CreateDate = now,
            UpdateDate = now,
            Description = request.Description is { Length: > 0 } description ? description : null,
            DefaultVersionId = "v1",
            Tags = request.Tags ?? [],
        };
        policy.Versions.Add(new IamPolicyVersion("v1", IamPolicyDocument.Parse(request.PolicyDocument!), now));
        _store.Policies[key] = policy;
        var created = Described(policy);
        created.Description = null;
        return new CreatePolicyResponse { Policy = created };
    }

    public override GetPolicyResponse GetPolicy(GetPolicyRequest request) =>
        new() { Policy = Described(Policy("GetPolicy", request.PolicyArn!)) };

    public override ListPoliciesResponse ListPolicies(ListPoliciesRequest request)
    {
        var prefix = PathOf(request.PathPrefix);
        Authorize("ListPolicies", ArnOf("policy", prefix, string.Empty));
        var policies = new List<IamManagedPolicy>();
        if (request.Scope is not "AWS")
        {
            policies.AddRange(_store.Policies.Values);
        }

        if (request.Scope is not "Local")
        {
            policies.AddRange(AwsManagedPolicies.All.Values);
        }

        var uses = Uses();
        var matching = policies
            .Where(policy => policy.Path.StartsWith(prefix, StringComparison.Ordinal))
            .Where(policy =>
            {
                var (attached, bounding) = uses.TryGetValue(IamStore.Key(policy.Arn), out var use) ? use : default;
                return (request.OnlyAttached is not true || attached > 0)
                    && request.PolicyUsageFilter switch
                    {
                        "PermissionsPolicy" => attached > 0,
                        "PermissionsBoundary" => bounding > 0,
                        _ => true,
                    };
            })
            .OrderBy(policy => policy.Arn, StringComparer.Ordinal)
            .Select(policy => new KeyValuePair<string, IamManagedPolicy>(policy.Arn, policy));
        var (page, marker) = Page(matching, request.Marker, request.MaxItems, "policies");
        return new ListPoliciesResponse
        {
            Policies = page.ConvertAll(policy => Listed(policy, uses)),
            IsTruncated = marker is not null,
            Marker = marker,
        };
    }

    public override DeletePolicyResponse DeletePolicy(DeletePolicyRequest request)
    {
        CheckPolicyArn(request.PolicyArn!);
        if (IsAwsManaged(request.PolicyArn!))
        {
            throw IamErrors.AccessDenied("Cannot delete policies outside your own account.");
        }

        var policy = Policy("DeletePolicy", request.PolicyArn!);
        if (policy.Versions.Count > 1)
        {
            throw IamErrors.DeleteConflict(
                "This policy has more than one version. Before you delete a policy, you must delete the policy's versions. The default version is deleted with the policy.");
        }

        if (Uses().ContainsKey(IamStore.Key(policy.Arn)))
        {
            throw IamErrors.DeleteConflict("Cannot delete a policy attached to entities.");
        }

        _store.Policies.Remove(IamStore.Key(policy.Name));
        return new DeletePolicyResponse();
    }

    public override CreatePolicyVersionResponse CreatePolicyVersion(CreatePolicyVersionRequest request)
    {
        CheckOwnPolicyArn(request.PolicyArn!);
        CheckManagedPolicy(request.PolicyDocument!);
        var policy = Policy(
            "CreatePolicyVersion", request.PolicyArn!, missing: $"Policy {request.PolicyArn} does not exist or is not attachable.");
        if (policy.Versions.Count >= MaxPolicyVersions)
        {
            throw IamErrors.LimitExceeded(
                "A managed policy can have up to 5 versions. Before you create a new version, you must delete an existing version.");
        }

        var version = new IamPolicyVersion(
            "v" + policy.NextVersion++.ToString(CultureInfo.InvariantCulture), IamPolicyDocument.Parse(request.PolicyDocument!), _store.Now);
        policy.Versions.Add(version);
        policy.UpdateDate = version.CreateDate;
        if (request.SetAsDefault == true)
        {
            policy.DefaultVersionId = version.Id;
        }

        return new CreatePolicyVersionResponse { PolicyVersion = Described(policy, version, withDocument: false) };
    }

    public override GetPolicyVersionResponse GetPolicyVersion(GetPolicyVersionRequest request)
    {
        var policy = Policy(
            "GetPolicyVersion", request.PolicyArn!, missing: $"Policy {request.PolicyArn} version {request.VersionId} does not exist or is not attachable.");
        return new GetPolicyVersionResponse { PolicyVersion = Described(policy, Version(policy, request.VersionId!), withDocument: true) };
    }

    public override ListPolicyVersionsResponse ListPolicyVersions(ListPolicyVersionsRequest request)
    {
        var policy = Policy(
            "ListPolicyVersions", request.PolicyArn!, missing: $"Policy {request.PolicyArn} does not exist or is not attachable.");
        var newestFirst = Enumerable.Reverse(policy.Versions).ToList();
        var (versions, marker) = PageInOrder(newestFirst, request.Marker, request.MaxItems, "versions");
        return new ListPolicyVersionsResponse
        {
            Versions = versions.ConvertAll(version => Described(policy, version, withDocument: false)),
            IsTruncated = marker is not null,
            Marker = marker,
        };
    }

    public override SetDefaultPolicyVersionResponse SetDefaultPolicyVersion(SetDefaultPolicyVersionRequest request)
    {
        var policy = OwnPolicy("SetDefaultPolicyVersion", request.PolicyArn!);
        policy.DefaultVersionId = Version(policy, request.VersionId!).Id;
        policy.UpdateDate = _store.Now;
        return new SetDefaultPolicyVersionResponse();
    }

    public override DeletePolicyVersionResponse DeletePolicyVersion(DeletePolicyVersionRequest request)
    {
        var policy = OwnPolicy("DeletePolicyVersion", request.PolicyArn!);
        var version = Version(policy, request.VersionId!);
        if (version.Id == policy.DefaultVersionId)
        {
            throw IamErrors.DeleteConflict("Cannot delete the default version of a policy.");
        }

        policy.Versions.Remove(version);
        return new DeletePolicyVersionResponse();
    }

    public override ListEntitiesForPolicyResponse ListEntitiesForPolicy(ListEntitiesForPolicyRequest request)
    {
        var arn = Policy(
            "ListEntitiesForPolicy", request.PolicyArn!, missing: $"Policy {request.PolicyArn} does not exist or is not attachable.").Arn;
        var prefix = PathOf(request.PathPrefix);
        var entities = _store.Identities
            .Where(identity => request.EntityFilter switch
            {
                "User" => identity is IamUser,
                "Group" => identity is IamGroup,
                "Role" => identity is IamRole,
                null => true,
                _ => false,
            })
            .Where(identity => identity.Path.StartsWith(prefix, StringComparison.Ordinal))
            .Where(identity =>
                (request.PolicyUsageFilter != "PermissionsBoundary" && identity.AttachedPolicies.Exists(attached => SamePolicy(attached, arn)))
                || (request.PolicyUsageFilter != "PermissionsPolicy" && identity is IamPrincipal { PermissionsBoundary: { } boundary } && SamePolicy(boundary, arn)))
            .Select(identity => new KeyValuePair<string, IamIdentity>($"{identity.Kind}/{IamStore.Key(identity.Name)}", identity))
            .OrderBy(entity => entity.Key, StringComparer.Ordinal);
        var (page, marker) = Page(entities, request.Marker, request.MaxItems, "entities:" + arn);
        return new ListEntitiesForPolicyResponse
        {
            PolicyGroups = page.OfType<IamGroup>().Select(group => new PolicyGroup { GroupName = group.Name, GroupId = group.Id }).ToList(),
            PolicyUsers = page.OfType<IamUser>().Select(user => new PolicyUser { UserName = user.Name, UserId = user.Id }).ToList(),
            PolicyRoles = page.OfType<IamRole>().Select(role => new PolicyRole { RoleName = role.Name, RoleId = role.Id }).ToList(),
            IsTruncated = marker is not null,
            Marker = marker,
        };
    }

    /// <summary>The managed policy a request names, the account's own or one of AWS's, once the caller is allowed to act on it.</summary>
    private IamManagedPolicy Policy(string action, string arn, string? label = null, string? missing = null, Action<IamRequestContext>? describe = null)
    {
        CheckPolicyArn(arn);
        var policy = _store.FindPolicy(arn);
        Authorize(action, arn, label ?? $"policy {arn}", policy?.Tags, describe);
        return policy ?? throw IamErrors.NoSuchEntity(missing ?? $"Policy {arn} was not found.");
    }

    /// <summary>The managed policy a request changes, which can't be one of AWS's.</summary>
    private IamManagedPolicy OwnPolicy(string action, string arn, Action<IamRequestContext>? describe = null)
    {
        CheckOwnPolicyArn(arn);
        return Policy(action, arn, describe: describe);
    }

    private static void CheckOwnPolicyArn(string arn)
    {
        CheckPolicyArn(arn);
        if (IsAwsManaged(arn))
        {
            throw IamErrors.InvalidInput($"Policy {arn} is an AWS managed policy, which cannot be modified.");
        }
    }

    private static bool IsAwsManaged(string arn) => Arn.TryParse(arn, out var parsed) && parsed.Account == "aws";

    /// <summary>
    /// Checks that <paramref name="arn"/> is a policy's. The operations that attach a policy
    /// (<paramref name="attaching"/>) word some refusals differently.
    /// </summary>
    private static void CheckPolicyArn(string arn, bool attaching = false)
    {
        const string prefix = "policy/";
        if (!Arn.TryParse(arn, out var parsed))
        {
            throw IamErrors.Validation(attaching ? $"ARN {arn} is not valid." : "Invalid ARN:  Could not be parsed!");
        }

        var name = parsed.Resource.Substring(parsed.Resource.LastIndexOf('/') + 1);
        if (parsed.Service != "iam" || parsed.Region.Length > 0
            || !(parsed.Account == "aws" || AwsAccountId.IsValid(parsed.Account))
            || !parsed.Resource.StartsWith(prefix, StringComparison.Ordinal) || name.Length == 0)
        {
            var refusal = $"ARN {arn} is not valid.";
            throw attaching ? IamErrors.Validation(refusal) : IamErrors.InvalidInput(refusal);
        }

        if (name.Length > 128 || parsed.Resource.Length - name.Length > prefix.Length + 511)
        {
            throw IamErrors.Validation("Invalid ARN:  Could not be parsed!");
        }
    }

    private static void CheckManagedPolicy(string document)
    {
        if (SizeOf(document) > MaxManagedPolicySize)
        {
            throw IamErrors.QuotaExceeded("PolicySize", MaxManagedPolicySize);
        }

        IamPolicyValidation.CheckManaged(document);
    }

    /// <summary>The size a policy's quota counts, which leaves out whitespace.</summary>
    private static int SizeOf(string document) => document.Count(c => !char.IsWhiteSpace(c));

    private static IamPolicyVersion Version(IamManagedPolicy policy, string id) =>
        policy.Versions.Find(version => version.Id == id)
        ?? throw IamErrors.NoSuchEntity($"Policy {policy.Arn} version {id} does not exist or is not attachable.");

    private static bool SamePolicy(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>How many identities each policy is attached to, and how many it bounds, by <see cref="IamStore.Key"/> of its ARN.</summary>
    private Dictionary<string, (int Attached, int Bounding)> Uses()
    {
        var uses = new Dictionary<string, (int Attached, int Bounding)>(StringComparer.Ordinal);
        foreach (var identity in _store.Identities)
        {
            foreach (var arn in identity.AttachedPolicies)
            {
                Count(arn, attached: 1, bounding: 0);
            }

            if (identity is IamPrincipal { PermissionsBoundary: { } boundary })
            {
                Count(boundary, attached: 0, bounding: 1);
            }
        }

        return uses;

        void Count(string arn, int attached, int bounding)
        {
            var key = IamStore.Key(arn);
            var use = uses.TryGetValue(key, out var held) ? held : default;
            uses[key] = (use.Attached + attached, use.Bounding + bounding);
        }
    }

    /// <summary>A policy as a listing shows it, without its description and tags.</summary>
    private static Policy Listed(IamManagedPolicy policy, Dictionary<string, (int Attached, int Bounding)> uses)
    {
        var (attached, bounding) = uses.TryGetValue(IamStore.Key(policy.Arn), out var use) ? use : default;
        return new Policy
        {
            PolicyName = policy.Name,
            PolicyId = policy.Id,
            Arn = policy.Arn,
            Path = policy.Path,
            DefaultVersionId = policy.DefaultVersionId,
            AttachmentCount = attached,
            PermissionsBoundaryUsageCount = bounding,
            IsAttachable = policy.IsAttachable,
            CreateDate = policy.CreateDate,
            UpdateDate = policy.UpdateDate,
        };
    }

    private Policy Described(IamManagedPolicy policy)
    {
        var shown = Listed(policy, Uses());
        shown.Description = policy.Description;
        // GetPolicy answers an empty list rather than none.
        shown.Tags = policy.Tags;
        return shown;
    }

    private static PolicyVersion Described(IamManagedPolicy policy, IamPolicyVersion version, bool withDocument) => new()
    {
        VersionId = version.Id,
        IsDefaultVersion = version.Id == policy.DefaultVersionId,
        CreateDate = version.CreateDate,
        Document = withDocument && version.Document is { } document ? Encoded(document) : null,
    };
}
