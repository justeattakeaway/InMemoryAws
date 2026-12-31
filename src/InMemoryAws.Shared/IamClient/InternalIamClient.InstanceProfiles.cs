using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    public override CreateInstanceProfileResponse CreateInstanceProfile(CreateInstanceProfileRequest request)
    {
        CheckTags(request.Tags, ofPrincipal: false);
        var path = PathOf(request.Path);
        var arn = ArnOf("instance-profile", path, request.InstanceProfileName!);
        Authorize("CreateInstanceProfile", arn, describe: Writes(request.Tags));
        var key = IamStore.Key(request.InstanceProfileName!);
        if (_store.InstanceProfiles.ContainsKey(key))
        {
            throw IamErrors.AlreadyExists($"Instance Profile {request.InstanceProfileName} already exists.");
        }

        CheckQuota(_store.InstanceProfiles.Count, "InstanceProfilesPerAccount", 1000);
        var profile = new IamInstanceProfile
        {
            Name = request.InstanceProfileName!,
            Path = path,
            Id = IamIds.NewInstanceProfileId(),
            Arn = arn,
            CreateDate = _store.Now,
            Tags = request.Tags ?? [],
        };
        _store.InstanceProfiles[key] = profile;
        return new CreateInstanceProfileResponse { InstanceProfile = Described(profile, withTags: true) };
    }

    public override GetInstanceProfileResponse GetInstanceProfile(GetInstanceProfileRequest request) =>
        new() { InstanceProfile = Described(Profile("GetInstanceProfile", request.InstanceProfileName!), withTags: true) };

    public override ListInstanceProfilesResponse ListInstanceProfiles(ListInstanceProfilesRequest request)
    {
        var prefix = PathOf(request.PathPrefix);
        Authorize("ListInstanceProfiles", ArnOf("instance-profile", prefix, string.Empty));
        var (profiles, marker) = Page(
            _store.InstanceProfiles.Where(p => p.Value.Path.StartsWith(prefix, StringComparison.Ordinal)), request.Marker, request.MaxItems, "profiles");
        return new ListInstanceProfilesResponse
        {
            InstanceProfiles = profiles.ConvertAll(profile => Described(profile, withTags: false)),
            IsTruncated = marker is not null,
            Marker = marker,
        };
    }

    public override ListInstanceProfilesForRoleResponse ListInstanceProfilesForRole(ListInstanceProfilesForRoleRequest request)
    {
        var role = IamStore.Key(Role("ListInstanceProfilesForRole", request.RoleName!).Name);
        var (profiles, marker) = Page(_store.InstanceProfiles.Where(p => p.Value.Role == role), request.Marker, request.MaxItems, "role-profiles");
        return new ListInstanceProfilesForRoleResponse
        {
            InstanceProfiles = profiles.ConvertAll(profile => Described(profile, withTags: false)),
            IsTruncated = marker is not null,
            Marker = marker,
        };
    }

    public override DeleteInstanceProfileResponse DeleteInstanceProfile(DeleteInstanceProfileRequest request)
    {
        var profile = Profile("DeleteInstanceProfile", request.InstanceProfileName!);
        if (profile.Role is not null)
        {
            throw IamErrors.DeleteConflict("Cannot delete entity, must remove roles from instance profile first.");
        }

        _store.InstanceProfiles.Remove(IamStore.Key(profile.Name));
        return new DeleteInstanceProfileResponse();
    }

    public override AddRoleToInstanceProfileResponse AddRoleToInstanceProfile(AddRoleToInstanceProfileRequest request)
    {
        var profile = Profile("AddRoleToInstanceProfile", request.InstanceProfileName!);
        var role = RoleOf(request.RoleName!);
        CheckModifiable(role);
        CheckQuota(profile.Role is null ? 0 : 1, "InstanceSessionsPerInstanceProfile", 1);
        profile.Role = IamStore.Key(role.Name);
        return new AddRoleToInstanceProfileResponse();
    }

    public override RemoveRoleFromInstanceProfileResponse RemoveRoleFromInstanceProfile(RemoveRoleFromInstanceProfileRequest request)
    {
        var profile = Profile("RemoveRoleFromInstanceProfile", request.InstanceProfileName!);
        if (profile.Role != IamStore.Key(request.RoleName!))
        {
            throw IamErrors.NoSuchEntity($"Role {request.RoleName} in Instance Profile {request.InstanceProfileName} cannot be found.");
        }

        profile.Role = null;
        return new RemoveRoleFromInstanceProfileResponse();
    }

    private IamInstanceProfile Profile(string action, string name, Action<IamRequestContext>? describe = null)
    {
        var profile = _store.InstanceProfiles.TryGetValue(IamStore.Key(name), out var held) ? held : null;
        Authorize(action, profile?.Arn ?? ArnOf("instance-profile", "/", name), $"instance profile {name}", profile?.Tags, describe);
        return profile ?? throw IamErrors.NoSuchEntity($"Instance Profile {name} cannot be found.");
    }

    /// <summary>The role an instance profile operation names, which its policy check is not about.</summary>
    private IamRole RoleOf(string name) => _store.Roles.TryGetValue(IamStore.Key(name), out var role)
        ? role
        : throw IamErrors.NoSuchEntity($"The role with name {name} cannot be found.");

    private InstanceProfile Described(IamInstanceProfile profile, bool withTags) => new()
    {
        Path = profile.Path,
        InstanceProfileName = profile.Name,
        InstanceProfileId = profile.Id,
        Arn = profile.Arn,
        CreateDate = profile.CreateDate,
        Roles = profile.Role is { } role && _store.Roles.TryGetValue(role, out var held) ? [Listed(held)] : [],
        Tags = withTags ? profile.Tags : null,
    };
}
