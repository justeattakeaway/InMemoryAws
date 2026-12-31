using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    private const int MaxAccessKeysPerUser = 2;

    public override CreateAccessKeyResponse CreateAccessKey(CreateAccessKeyRequest request)
    {
        var user = UserOrCaller("CreateAccessKey", request.UserName);
        CheckQuota(KeysOf(user).Count(), "AccessKeysPerUser", MaxAccessKeysPerUser);
        var key = new IamAccessKey
        {
            Id = IamIds.NewAccessKeyId(IamIds.LongTermKeyPrefix, AccountId),
            Secret = IamIds.NewSecret(),
            User = user,
            CreateDate = _store.Now,
        };
        _store.AccessKeys[key.Id] = key;
        return new CreateAccessKeyResponse
        {
            AccessKey = new AccessKey
            {
                UserName = user.Name,
                AccessKeyId = key.Id,
                Status = Status(key),
                SecretAccessKey = key.Secret,
                CreateDate = key.CreateDate,
            },
        };
    }

    public override ListAccessKeysResponse ListAccessKeys(ListAccessKeysRequest request)
    {
        var user = UserOrCaller("ListAccessKeys", request.UserName);
        var (keys, marker) = PageInOrder(KeysOf(user).ToList(), request.Marker, request.MaxItems, "access-keys");
        return new ListAccessKeysResponse
        {
            AccessKeyMetadata = keys.ConvertAll(key => new AccessKeyMetadata
            {
                UserName = user.Name,
                AccessKeyId = key.Id,
                Status = Status(key),
                CreateDate = key.CreateDate,
            }),
            IsTruncated = marker is not null,
            Marker = marker,
        };
    }

    public override UpdateAccessKeyResponse UpdateAccessKey(UpdateAccessKeyRequest request)
    {
        KeyOf(UserOrCaller("UpdateAccessKey", request.UserName), request.AccessKeyId!).IsActive = request.Status == "Active";
        return new UpdateAccessKeyResponse();
    }

    public override DeleteAccessKeyResponse DeleteAccessKey(DeleteAccessKeyRequest request)
    {
        _store.Retire(KeyOf(UserOrCaller("DeleteAccessKey", request.UserName), request.AccessKeyId!));
        return new DeleteAccessKeyResponse();
    }

    public override GetAccessKeyLastUsedResponse GetAccessKeyLastUsed(GetAccessKeyLastUsedRequest request)
    {
        if (!_store.AccessKeys.TryGetValue(request.AccessKeyId!, out var key))
        {
            // IAM doesn't say whether the key is another account's or no key at all.
            throw IamErrors.AccessDenied(
                $"User: {_caller.Arn} is not authorized to perform iam:GetAccessKeyLastUsed on resource: access key {request.AccessKeyId}");
        }

        Authorize("GetAccessKeyLastUsed", key.User.Arn, $"user {key.User.Name}", key.User.Tags);
        return new GetAccessKeyLastUsedResponse
        {
            UserName = key.User.Name,
            AccessKeyLastUsed = new AccessKeyLastUsed
            {
                LastUsedDate = key.LastUsed,
                ServiceName = key.LastUsedService ?? "N/A",
                Region = key.LastUsedRegion ?? "N/A",
            },
        };
    }

    private IEnumerable<IamAccessKey> KeysOf(IamUser user) => _store.AccessKeys.Values
        .Where(key => ReferenceEquals(key.User, user))
        .OrderBy(key => key.CreateDate)
        .ThenBy(key => key.Id, StringComparer.Ordinal);

    private IamAccessKey KeyOf(IamUser user, string id) =>
        _store.AccessKeys.TryGetValue(id, out var key) && ReferenceEquals(key.User, user)
            ? key
            : throw IamErrors.NoSuchEntity($"The Access Key with id {id} cannot be found.");

    private static string Status(IamAccessKey key) => key.IsActive ? "Active" : "Inactive";
}
