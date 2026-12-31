using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    private const int MaxGroupsPerUser = 10;

    public override CreateGroupResponse CreateGroup(CreateGroupRequest request)
    {
        var path = PathOf(request.Path);
        var arn = ArnOf("group", path, request.GroupName!);
        Authorize("CreateGroup", arn);
        var key = IamStore.Key(request.GroupName!);
        if (_store.Groups.ContainsKey(key))
        {
            throw IamErrors.AlreadyExists($"Group with name {request.GroupName} already exists.");
        }

        CheckQuota(_store.Groups.Count, "GroupsPerAccount", 300);
        var group = new IamGroup
        {
            Name = request.GroupName!,
            Path = path,
            Id = IamIds.NewGroupId(),
            Arn = arn,
            CreateDate = _store.Now,
        };
        _store.Groups[key] = group;
        return new CreateGroupResponse { Group = Described(group) };
    }

    public override GetGroupResponse GetGroup(GetGroupRequest request)
    {
        var group = Group("GetGroup", request.GroupName!);
        var (users, marker) = Page(_store.Users.Where(u => u.Value.Groups.Contains(IamStore.Key(group.Name))), request.Marker, request.MaxItems, "group-users");
        return new GetGroupResponse
        {
            Group = Described(group),
            Users = users.ConvertAll(Listed),
            IsTruncated = marker is not null,
            Marker = marker,
        };
    }

    public override ListGroupsResponse ListGroups(ListGroupsRequest request)
    {
        var prefix = PathOf(request.PathPrefix);
        Authorize("ListGroups", ArnOf("group", prefix, string.Empty));
        var (groups, marker) = Page(_store.Groups.Where(g => g.Value.Path.StartsWith(prefix, StringComparison.Ordinal)), request.Marker, request.MaxItems, "groups");
        return new ListGroupsResponse { Groups = groups.ConvertAll(Described), IsTruncated = marker is not null, Marker = marker };
    }

    public override ListGroupsForUserResponse ListGroupsForUser(ListGroupsForUserRequest request)
    {
        var user = User("ListGroupsForUser", request.UserName!);
        var (groups, marker) = Page(_store.Groups.Where(g => user.Groups.Contains(g.Key)), request.Marker, request.MaxItems, "user-groups");
        return new ListGroupsForUserResponse { Groups = groups.ConvertAll(Described), IsTruncated = marker is not null, Marker = marker };
    }

    public override UpdateGroupResponse UpdateGroup(UpdateGroupRequest request)
    {
        var group = Group("UpdateGroup", request.GroupName!);
        var name = request.NewGroupName ?? group.Name;
        var path = request.NewPath ?? group.Path;
        var arn = ArnOf("group", path, name);
        if (arn != group.Arn)
        {
            Authorize("UpdateGroup", arn, $"group {name}");
        }

        var (key, newKey) = (IamStore.Key(group.Name), IamStore.Key(name));
        if (newKey != key && _store.Groups.ContainsKey(newKey))
        {
            throw IamErrors.AlreadyExists($"Group with name {name} already exists.");
        }

        _store.Groups.Remove(key);
        _store.Groups[newKey] = group;
        foreach (var user in _store.Users.Values.Where(u => u.Groups.Remove(key)))
        {
            user.Groups.Add(newKey);
        }

        group.Name = name;
        group.Path = path;
        group.Arn = arn;
        return new UpdateGroupResponse();
    }

    public override DeleteGroupResponse DeleteGroup(DeleteGroupRequest request)
    {
        var group = Group("DeleteGroup", request.GroupName!);
        var key = IamStore.Key(group.Name);
        if (_store.Users.Values.Any(u => u.Groups.Contains(key)))
        {
            throw IamErrors.DeleteConflict("Cannot delete entity, must remove users from group first.");
        }

        CheckNoPolicies(group);
        _store.Groups.Remove(key);
        return new DeleteGroupResponse();
    }

    public override AddUserToGroupResponse AddUserToGroup(AddUserToGroupRequest request)
    {
        var group = Group("AddUserToGroup", request.GroupName!);
        var user = Member(request.UserName!);
        var key = IamStore.Key(group.Name);
        if (!user.Groups.Contains(key) && user.Groups.Count >= MaxGroupsPerUser)
        {
            throw IamErrors.LimitExceeded($"The maximum number of groups per user is exceeded for user: {user.Name}.");
        }

        user.Groups.Add(key);
        return new AddUserToGroupResponse();
    }

    public override RemoveUserFromGroupResponse RemoveUserFromGroup(RemoveUserFromGroupRequest request)
    {
        // When neither is there, the user is the one named.
        var group = Group(
            "RemoveUserFromGroup",
            request.GroupName!,
            missing: _store.Users.ContainsKey(IamStore.Key(request.UserName!)) ? null : $"The user with name {request.UserName} cannot be found.");
        Member(request.UserName!).Groups.Remove(IamStore.Key(group.Name));
        return new RemoveUserFromGroupResponse();
    }

    /// <summary>The user a group operation names, which its policy check is not about.</summary>
    private IamUser Member(string name) => _store.Users.TryGetValue(IamStore.Key(name), out var user)
        ? user
        : throw IamErrors.NoSuchEntity($"The user with name {name} cannot be found.");

    private static Group Described(IamGroup group) => new()
    {
        Path = group.Path,
        GroupName = group.Name,
        GroupId = group.Id,
        Arn = group.Arn,
        CreateDate = group.CreateDate,
    };
}
