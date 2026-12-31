using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    private const int MaxTags = 50;

    private const string TooManyTags = "The number of tags has reached the maximum limit.";

    public override TagUserResponse TagUser(TagUserRequest request)
    {
        CheckTags(request.Tags, ofPrincipal: true);
        var user = User("TagUser", request.UserName!, Writes(request.Tags));
        user.Tags = Merge(user.Tags, request.Tags!, ofPrincipal: true);
        return new TagUserResponse();
    }

    public override UntagUserResponse UntagUser(UntagUserRequest request)
    {
        var user = User("UntagUser", request.UserName!, Removes(request.TagKeys!));
        user.Tags = Without(user.Tags, request.TagKeys!, ofPrincipal: true);
        return new UntagUserResponse();
    }

    public override ListUserTagsResponse ListUserTags(ListUserTagsRequest request)
    {
        var (tags, marker) = PageOf(User("ListUserTags", request.UserName!).Tags, request.Marker, request.MaxItems);
        return new ListUserTagsResponse { Tags = tags, IsTruncated = marker is not null, Marker = marker };
    }

    public override TagRoleResponse TagRole(TagRoleRequest request)
    {
        CheckTags(request.Tags, ofPrincipal: true);
        var role = Role("TagRole", request.RoleName!, Writes(request.Tags));
        role.Tags = Merge(role.Tags, request.Tags!, ofPrincipal: true);
        return new TagRoleResponse();
    }

    public override UntagRoleResponse UntagRole(UntagRoleRequest request)
    {
        var role = Role("UntagRole", request.RoleName!, Removes(request.TagKeys!));
        role.Tags = Without(role.Tags, request.TagKeys!, ofPrincipal: true);
        return new UntagRoleResponse();
    }

    public override ListRoleTagsResponse ListRoleTags(ListRoleTagsRequest request)
    {
        var (tags, marker) = PageOf(Role("ListRoleTags", request.RoleName!).Tags, request.Marker, request.MaxItems);
        return new ListRoleTagsResponse { Tags = tags, IsTruncated = marker is not null, Marker = marker };
    }

    public override TagPolicyResponse TagPolicy(TagPolicyRequest request)
    {
        CheckTags(request.Tags, ofPrincipal: false);
        CheckTaggablePolicy(request.PolicyArn!);
        var policy = Policy("TagPolicy", request.PolicyArn!, describe: Writes(request.Tags));
        policy.Tags = Merge(policy.Tags, request.Tags!, ofPrincipal: false);
        return new TagPolicyResponse();
    }

    public override UntagPolicyResponse UntagPolicy(UntagPolicyRequest request)
    {
        CheckTaggablePolicy(request.PolicyArn!);
        if (request.TagKeys!.Count == 0)
        {
            throw IamErrors.InvalidInput("The provided tag keys must not be null/empty.");
        }

        var policy = Policy("UntagPolicy", request.PolicyArn!, describe: Removes(request.TagKeys!));
        policy.Tags = Without(policy.Tags, request.TagKeys!, ofPrincipal: false);
        return new UntagPolicyResponse();
    }

    private static void CheckTaggablePolicy(string arn)
    {
        if (IsAwsManaged(arn))
        {
            throw IamErrors.InvalidInput("Tags not supported for policies in this domain");
        }
    }

    public override ListPolicyTagsResponse ListPolicyTags(ListPolicyTagsRequest request)
    {
        var (tags, marker) = PageOf(Policy("ListPolicyTags", request.PolicyArn!, label: request.PolicyArn).Tags, request.Marker, request.MaxItems);
        return new ListPolicyTagsResponse { Tags = tags, IsTruncated = marker is not null, Marker = marker };
    }

    public override TagInstanceProfileResponse TagInstanceProfile(TagInstanceProfileRequest request)
    {
        CheckTags(request.Tags, ofPrincipal: false);
        var profile = Profile("TagInstanceProfile", request.InstanceProfileName!, Writes(request.Tags));
        profile.Tags = Merge(profile.Tags, request.Tags!, ofPrincipal: false);
        return new TagInstanceProfileResponse();
    }

    public override UntagInstanceProfileResponse UntagInstanceProfile(UntagInstanceProfileRequest request)
    {
        var profile = Profile("UntagInstanceProfile", request.InstanceProfileName!, Removes(request.TagKeys!));
        profile.Tags = Without(profile.Tags, request.TagKeys!, ofPrincipal: false);
        return new UntagInstanceProfileResponse();
    }

    public override ListInstanceProfileTagsResponse ListInstanceProfileTags(ListInstanceProfileTagsRequest request)
    {
        var (tags, marker) = PageOf(Profile("ListInstanceProfileTags", request.InstanceProfileName!).Tags, request.Marker, request.MaxItems);
        return new ListInstanceProfileTagsResponse { Tags = tags, IsTruncated = marker is not null, Marker = marker };
    }

    /// <summary>
    /// Refuses tags IAM doesn't take. A user's or role's keys differ by more than case
    /// (<paramref name="ofPrincipal"/>), because policies read them as <c>aws:PrincipalTag</c>.
    /// </summary>
    private static void CheckTags(List<Tag>? tags, bool ofPrincipal)
    {
        if (tags is null)
        {
            return;
        }

        if (tags.Exists(tag => tag.Key!.StartsWith("aws:", StringComparison.OrdinalIgnoreCase)))
        {
            throw IamErrors.InvalidInput("Tag keys beginning with aws: are reserved for system use.");
        }

        if (tags.Select(tag => tag.Key!).Distinct(TagKeys(ofPrincipal)).Count() != tags.Count)
        {
            throw IamErrors.InvalidInput(ofPrincipal
                ? "Duplicate tag keys found. Please note that Tag keys are case insensitive."
                : "Duplicate tag keys found.");
        }
    }

    private static StringComparer TagKeys(bool ofPrincipal) => ofPrincipal ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static Action<IamRequestContext> Removes(List<string> keys) => request => request.Set("aws:TagKeys", keys);

    private static List<Tag> Merge(List<Tag> held, List<Tag> added, bool ofPrincipal)
    {
        var comparer = TagKeys(ofPrincipal);
        var merged = held.ToList();
        foreach (var tag in added)
        {
            // A key already there keeps its place, and its case.
            var index = merged.FindIndex(existing => comparer.Equals(existing.Key, tag.Key));
            if (index >= 0)
            {
                merged[index] = new Tag { Key = merged[index].Key, Value = tag.Value };
            }
            else
            {
                merged.Add(tag);
            }
        }

        return merged.Count <= MaxTags ? merged : throw IamErrors.LimitExceeded(TooManyTags);
    }

    private static List<Tag> Without(List<Tag> held, List<string> keys, bool ofPrincipal) =>
        held.Where(tag => !keys.Contains(tag.Key!, TagKeys(ofPrincipal))).ToList();

    private static (List<Tag> Tags, string? Marker) PageOf(List<Tag> tags, string? marker, int? maxItems) =>
        PageInOrder(tags, marker, maxItems, "tags");

    /// <summary>Tags as a response shows them: left out when there are none.</summary>
    private static List<Tag>? Shown(List<Tag> tags) => tags.Count == 0 ? null : tags;
}
