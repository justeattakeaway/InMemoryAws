using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    public override CreateUserResponse CreateUser(CreateUserRequest request)
    {
        CheckTags(request.Tags, ofPrincipal: true);
        var path = PathOf(request.Path);
        var arn = ArnOf("user", path, request.UserName!);
        Authorize("CreateUser", arn, describe: context =>
        {
            Writes(request.Tags)(context);
            context.Set("iam:PermissionsBoundary", request.PermissionsBoundary);
        });
        if (request.PermissionsBoundary is { } boundary)
        {
            CheckBoundary(boundary, "user");
        }

        var key = IamStore.Key(request.UserName!);
        if (_store.Users.ContainsKey(key))
        {
            throw IamErrors.AlreadyExists($"User with name {request.UserName} already exists.");
        }

        CheckQuota(_store.Users.Count, "UserLimit", 5000);
        var user = new IamUser
        {
            Name = request.UserName!,
            Path = path,
            Id = IamIds.NewUserId(),
            Arn = arn,
            CreateDate = _store.Now,
            PermissionsBoundary = request.PermissionsBoundary,
            Tags = request.Tags ?? [],
        };
        _store.Users[key] = user;
        _store.Recall(user);
        return new CreateUserResponse { User = Described(user) };
    }

    public override GetUserResponse GetUser(GetUserRequest request)
    {
        if (request.UserName is null && _caller is { Principal: null, Session: null })
        {
            // The account's root user, which isn't one of its users.
            return new GetUserResponse
            {
                User = new User { UserId = AccountId, Arn = _caller.Arn, CreateDate = DateTimeOffset.UnixEpoch.UtcDateTime },
            };
        }

        return new GetUserResponse { User = Described(UserOrCaller("GetUser", request.UserName)) };
    }

    public override ListUsersResponse ListUsers(ListUsersRequest request)
    {
        var prefix = PathOf(request.PathPrefix);
        Authorize("ListUsers", ArnOf("user", prefix, string.Empty));
        var (users, marker) = Page(_store.Users.Where(u => u.Value.Path.StartsWith(prefix, StringComparison.Ordinal)), request.Marker, request.MaxItems, "users");
        return new ListUsersResponse { Users = users.ConvertAll(Listed), IsTruncated = marker is not null, Marker = marker };
    }

    public override UpdateUserResponse UpdateUser(UpdateUserRequest request)
    {
        var user = User("UpdateUser", request.UserName!);
        var name = request.NewUserName ?? user.Name;
        var path = request.NewPath ?? user.Path;
        var arn = ArnOf("user", path, name);
        if (arn != user.Arn)
        {
            Authorize("UpdateUser", arn, $"user {name}", user.Tags);
        }

        var (key, newKey) = (IamStore.Key(user.Name), IamStore.Key(name));
        if (newKey != key && _store.Users.ContainsKey(newKey))
        {
            throw IamErrors.AlreadyExists($"User with name {name} already exists.");
        }

        _store.Users.Remove(key);
        _store.Users[newKey] = user;
        user.Name = name;
        user.Path = path;
        user.Arn = arn;
        return new UpdateUserResponse();
    }

    public override DeleteUserResponse DeleteUser(DeleteUserRequest request)
    {
        var user = User("DeleteUser", request.UserName!);
        CheckNoPolicies(user);
        if (_store.AccessKeys.Values.Any(key => ReferenceEquals(key.User, user)))
        {
            throw IamErrors.DeleteConflict("Cannot delete entity, must delete access keys first.");
        }

        if (user.Groups.Count > 0)
        {
            throw IamErrors.DeleteConflict("Cannot delete entity, must remove users from group first.");
        }

        _store.Users.Remove(IamStore.Key(user.Name));
        _store.Forget(user);
        return new DeleteUserResponse();
    }

    public override PutUserPermissionsBoundaryResponse PutUserPermissionsBoundary(PutUserPermissionsBoundaryRequest request)
    {
        var user = User(
            "PutUserPermissionsBoundary",
            request.UserName!,
            context => context.Set("iam:PermissionsBoundary", request.PermissionsBoundary),
            $"User {request.UserName} was not found.");
        CheckBoundary(request.PermissionsBoundary!, "user");
        user.PermissionsBoundary = request.PermissionsBoundary;
        return new PutUserPermissionsBoundaryResponse();
    }

    public override DeleteUserPermissionsBoundaryResponse DeleteUserPermissionsBoundary(DeleteUserPermissionsBoundaryRequest request)
    {
        var user = User("DeleteUserPermissionsBoundary", request.UserName!, missing: $"User {request.UserName} was not found.");
        RemoveBoundary(user);
        return new DeleteUserPermissionsBoundaryResponse();
    }

    private static void RemoveBoundary(IamPrincipal principal)
    {
        if (principal.PermissionsBoundary is null)
        {
            throw IamErrors.NoSuchEntity($"Principal {principal.Id} does not have scope");
        }

        principal.PermissionsBoundary = null;
    }

    /// <summary>A user as a listing shows it, without its boundary and tags.</summary>
    private static User Listed(IamUser user) => new()
    {
        Path = user.Path,
        UserName = user.Name,
        UserId = user.Id,
        Arn = user.Arn,
        CreateDate = user.CreateDate,
    };

    private static User Described(IamUser user)
    {
        var shown = Listed(user);
        shown.PermissionsBoundary = Boundary(user);
        shown.Tags = Shown(user.Tags);
        return shown;
    }
}
