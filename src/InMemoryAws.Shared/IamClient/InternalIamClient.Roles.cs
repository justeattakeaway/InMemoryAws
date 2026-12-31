using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    private const int MaxTrustPolicySize = 2048;

    private const int DefaultSessionDuration = 3600;

    public override CreateRoleResponse CreateRole(CreateRoleRequest request)
    {
        CheckTrustPolicyForm(request.AssumeRolePolicyDocument!);
        CheckTags(request.Tags, ofPrincipal: true);
        var path = PathOf(request.Path);
        if (path.StartsWith("/aws-service-role", StringComparison.OrdinalIgnoreCase))
        {
            throw IamErrors.InvalidInput("Paths beginning with '/aws-service-role' are reserved for AWS Service Linked Roles");
        }

        if (request.RoleName!.StartsWith("AWSServiceRoleFor", StringComparison.OrdinalIgnoreCase))
        {
            throw IamErrors.InvalidInput("Role name prefix AWSServiceRoleFor can only be used for AWS Service Linked Roles");
        }

        var arn = ArnOf("role", path, request.RoleName);
        Authorize("CreateRole", arn, describe: context =>
        {
            Writes(request.Tags)(context);
            context.Set("iam:PermissionsBoundary", request.PermissionsBoundary);
        });
        IamPolicyValidation.CheckTrust(request.AssumeRolePolicyDocument!, PrincipalExists);
        if (request.PermissionsBoundary is { } boundary)
        {
            CheckBoundary(boundary, "role");
        }

        var key = IamStore.Key(request.RoleName);
        if (_store.Roles.ContainsKey(key))
        {
            throw IamErrors.AlreadyExists($"Role with name {request.RoleName} already exists.");
        }

        CheckQuota(_store.Roles.Count, "RoleLimit", 1000);
        var role = new IamRole
        {
            Name = request.RoleName,
            Path = path,
            Id = IamIds.NewRoleId(),
            Arn = arn,
            CreateDate = _store.Now,
            TrustPolicy = IamPolicyDocument.Parse(IamTrustPolicyText.Normalize(request.AssumeRolePolicyDocument!)),
            Description = request.Description is { Length: > 0 } description ? description : null,
            MaxSessionDuration = request.MaxSessionDuration ?? DefaultSessionDuration,
            MaxSigninSessionDuration = request.MaxSigninSessionDuration ?? DefaultSessionDuration,
            PermissionsBoundary = request.PermissionsBoundary,
            Tags = request.Tags ?? [],
        };
        _store.Roles[key] = role;
        _store.Recall(role);
        var created = Described(role);
        // CreateRole repeats the document as it was sent; the others answer IAM's own rendering of it.
        created.AssumeRolePolicyDocument = Encoded(request.AssumeRolePolicyDocument!);
        // It answers what it made, but not a session length the caller left to its default.
        created.MaxSessionDuration = request.MaxSessionDuration;
        created.MaxSigninSessionDuration = request.MaxSigninSessionDuration;
        created.RoleLastUsed = null;
        return new CreateRoleResponse { Role = created };
    }

    public override GetRoleResponse GetRole(GetRoleRequest request) =>
        new() { Role = Described(Role("GetRole", request.RoleName!)) };

    public override ListRolesResponse ListRoles(ListRolesRequest request)
    {
        var prefix = PathOf(request.PathPrefix);
        Authorize("ListRoles", ArnOf("role", prefix, string.Empty));
        var (roles, marker) = Page(_store.Roles.Where(r => r.Value.Path.StartsWith(prefix, StringComparison.Ordinal)), request.Marker, request.MaxItems, "roles");
        return new ListRolesResponse { Roles = roles.ConvertAll(Listed), IsTruncated = marker is not null, Marker = marker };
    }

    public override UpdateRoleResponse UpdateRole(UpdateRoleRequest request)
    {
        if (request is { ResetMaxSigninSessionDuration: true, MaxSigninSessionDuration: not null })
        {
            throw IamErrors.InvalidInput("MaxSigninSessionDuration and ResetMaxSigninSessionDuration cannot both be specified.");
        }

        var role = Role("UpdateRole", request.RoleName!);
        if (role.IsServiceLinked && request.MaxSessionDuration is not null)
        {
            throw IamErrors.UnmodifiableEntity($"{request.RoleName} is an AWS service linked role, max session duration cannot be changed.");
        }

        if (request.Description is { } description)
        {
            role.Description = description.Length == 0 ? null : description;
        }

        role.MaxSessionDuration = request.MaxSessionDuration ?? role.MaxSessionDuration;
        role.MaxSigninSessionDuration = request.ResetMaxSigninSessionDuration == true
            ? DefaultSessionDuration
            : request.MaxSigninSessionDuration ?? role.MaxSigninSessionDuration;
        return new UpdateRoleResponse();
    }

    public override UpdateRoleDescriptionResponse UpdateRoleDescription(UpdateRoleDescriptionRequest request)
    {
        var role = Role("UpdateRoleDescription", request.RoleName!);
        role.Description = request.Description is { Length: > 0 } description ? description : null;
        return new UpdateRoleDescriptionResponse { Role = Described(role) };
    }

    public override UpdateAssumeRolePolicyResponse UpdateAssumeRolePolicy(UpdateAssumeRolePolicyRequest request)
    {
        var role = Role("UpdateAssumeRolePolicy", request.RoleName!);
        CheckModifiable(role);
        CheckTrustPolicyForm(request.PolicyDocument!);
        IamPolicyValidation.CheckTrust(request.PolicyDocument!, PrincipalExists);
        role.TrustPolicy = IamPolicyDocument.Parse(IamTrustPolicyText.Normalize(request.PolicyDocument!));
        return new UpdateAssumeRolePolicyResponse();
    }

    public override DeleteRoleResponse DeleteRole(DeleteRoleRequest request)
    {
        var role = Role("DeleteRole", request.RoleName!);
        CheckModifiable(role);
        var key = IamStore.Key(role.Name);
        if (_store.InstanceProfiles.Values.Any(p => p.Role == key))
        {
            throw IamErrors.DeleteConflict("Cannot delete entity, must remove roles from instance profile first.");
        }

        CheckNoPolicies(role);
        _store.Roles.Remove(key);
        _store.Forget(role);
        return new DeleteRoleResponse();
    }

    public override PutRolePermissionsBoundaryResponse PutRolePermissionsBoundary(PutRolePermissionsBoundaryRequest request)
    {
        var role = Role("PutRolePermissionsBoundary", request.RoleName!, context => context.Set("iam:PermissionsBoundary", request.PermissionsBoundary));
        CheckModifiable(role);
        CheckBoundary(request.PermissionsBoundary!, "role");
        role.PermissionsBoundary = request.PermissionsBoundary;
        return new PutRolePermissionsBoundaryResponse();
    }

    public override DeleteRolePermissionsBoundaryResponse DeleteRolePermissionsBoundary(DeleteRolePermissionsBoundaryRequest request)
    {
        var role = Role("DeleteRolePermissionsBoundary", request.RoleName!);
        CheckModifiable(role);
        RemoveBoundary(role);
        return new DeleteRolePermissionsBoundaryResponse();
    }

    private static void CheckModifiable(IamRole role)
    {
        if (role.IsServiceLinked)
        {
            throw IamErrors.UnmodifiableEntity(
                $"Cannot perform the operation on the protected role '{role.Name}' - this role is only modifiable by AWS");
        }
    }

    /// <summary>What IAM checks about a trust policy before who is asking.</summary>
    private static void CheckTrustPolicyForm(string document)
    {
        if (SizeOf(document) > MaxTrustPolicySize)
        {
            throw IamErrors.QuotaExceeded("ACLSizePerRole", MaxTrustPolicySize);
        }

        IamPolicyValidation.CheckTrustForm(document);
    }

    /// <summary>
    /// Whether a trust policy's principal is there: a user or role of this account must be. One of another
    /// account is taken as it is, since the cloud can't look.
    /// </summary>
    private bool PrincipalExists(string principal)
    {
        if (!Arn.TryParse(principal, out var arn) || arn.Service != "iam" || arn.Account != AccountId || arn.Resource == "root")
        {
            return true;
        }

        var name = IamStore.Key(arn.Resource.Substring(arn.Resource.LastIndexOf('/') + 1));
        return arn.Resource.StartsWith("user/", StringComparison.Ordinal)
            ? _store.Users.TryGetValue(name, out var user) && user.Arn == principal
            : _store.Roles.TryGetValue(name, out var role) && role.Arn == principal;
    }

    /// <summary>A role as a listing shows it, without its boundary, tags and last use.</summary>
    private static Role Listed(IamRole role) => new()
    {
        Path = role.Path,
        RoleName = role.Name,
        RoleId = role.Id,
        Arn = role.Arn,
        CreateDate = role.CreateDate,
        AssumeRolePolicyDocument = Encoded(role.TrustPolicy),
        Description = role.Description,
        MaxSessionDuration = role.MaxSessionDuration,
        MaxSigninSessionDuration = role.MaxSigninSessionDuration,
    };

    private static Role Described(IamRole role)
    {
        var shown = Listed(role);
        shown.PermissionsBoundary = Boundary(role);
        shown.Tags = Shown(role.Tags);
        shown.RoleLastUsed = LastUse(role);
        return shown;
    }

    private static RoleLastUsed LastUse(IamRole role) => new() { LastUsedDate = role.LastUsed, Region = role.LastUsedRegion };
}
