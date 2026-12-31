using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

internal sealed partial class InternalIamClient
{
    public override GetAccountAuthorizationDetailsResponse GetAccountAuthorizationDetails(GetAccountAuthorizationDetailsRequest request)
    {
        Authorize("GetAccountAuthorizationDetails", "*");
        var wanted = request.Filter is { Count: > 0 } filter ? filter : null;
        var uses = Uses();
        var entries = new List<KeyValuePair<string, object>>();
        entries.AddRange(Wanted("Group", _store.Groups.Values).Select(g => Entry("1", g.Name, g)));
        entries.AddRange(Wanted("Role", _store.Roles.Values).Select(r => Entry("2", r.Name, r)));
        entries.AddRange(Wanted("User", _store.Users.Values).Select(u => Entry("3", u.Name, u)));
        entries.AddRange(Wanted("LocalManagedPolicy", _store.Policies.Values).Select(p => Entry("4", p.Arn, p)));

        // Of AWS's own policies, only those the account uses.
        entries.AddRange(Wanted("AWSManagedPolicy", AwsManagedPolicies.All.Where(p => uses.ContainsKey(p.Key)).Select(p => p.Value)).Select(p => Entry("5", p.Arn, p)));

        var (page, marker) = Page(entries.OrderBy(e => e.Key, StringComparer.Ordinal), request.Marker, request.MaxItems, "account");
        return new GetAccountAuthorizationDetailsResponse
        {
            GroupDetailList = page.OfType<IamGroup>().Select(Detail).ToList(),
            RoleDetailList = page.OfType<IamRole>().Select(Detail).ToList(),
            UserDetailList = page.OfType<IamUser>().Select(Detail).ToList(),
            Policies = page.OfType<IamManagedPolicy>().Select(policy => Detail(policy, uses)).ToList(),
            IsTruncated = marker is not null,
            Marker = marker,
        };

        IEnumerable<T> Wanted<T>(string kind, IEnumerable<T> all) => wanted is null || wanted.Contains(kind) ? all : [];

        static KeyValuePair<string, object> Entry(string order, string name, object entity) => new(order + IamStore.Key(name), entity);
    }

    private static List<PolicyDetail> InlineDetails(IamIdentity identity) => identity.InlinePolicies.Values
        .Select(policy => new PolicyDetail { PolicyName = policy.Name, PolicyDocument = Encoded(policy.Document) })
        .ToList();

    private UserDetail Detail(IamUser user) => new()
    {
        Path = user.Path,
        UserName = user.Name,
        UserId = user.Id,
        Arn = user.Arn,
        CreateDate = user.CreateDate,
        UserPolicyList = user.InlinePolicies.Count == 0 ? null : InlineDetails(user),
        GroupList = user.Groups.Select(name => _store.Groups[name].Name).ToList(),
        AttachedManagedPolicies = AttachedTo(user),
        PermissionsBoundary = Boundary(user),
        Tags = Shown(user.Tags),
    };

    private GroupDetail Detail(IamGroup group) => new()
    {
        Path = group.Path,
        GroupName = group.Name,
        GroupId = group.Id,
        Arn = group.Arn,
        CreateDate = group.CreateDate,
        GroupPolicyList = InlineDetails(group),
        AttachedManagedPolicies = AttachedTo(group),
    };

    private RoleDetail Detail(IamRole role) => new()
    {
        Path = role.Path,
        RoleName = role.Name,
        RoleId = role.Id,
        Arn = role.Arn,
        CreateDate = role.CreateDate,
        AssumeRolePolicyDocument = Encoded(_store.Principals.Shown(role.TrustPolicy)),
        InstanceProfileList = _store.InstanceProfiles.Values
            .Where(profile => profile.Role == IamStore.Key(role.Name))
            .Select(profile => Described(profile, withTags: false))
            .ToList(),
        RolePolicyList = InlineDetails(role),
        AttachedManagedPolicies = AttachedTo(role),
        PermissionsBoundary = Boundary(role),
        Tags = Shown(role.Tags),
        RoleLastUsed = LastUse(role),
    };

    private static ManagedPolicyDetail Detail(IamManagedPolicy policy, Dictionary<string, (int Attached, int Bounding)> uses)
    {
        var listed = Listed(policy, uses);
        return new ManagedPolicyDetail
        {
            PolicyName = listed.PolicyName,
            PolicyId = listed.PolicyId,
            Arn = listed.Arn,
            Path = listed.Path,
            DefaultVersionId = listed.DefaultVersionId,
            AttachmentCount = listed.AttachmentCount,
            PermissionsBoundaryUsageCount = listed.PermissionsBoundaryUsageCount,
            IsAttachable = listed.IsAttachable,
            Description = policy.Description,
            CreateDate = listed.CreateDate,
            UpdateDate = listed.UpdateDate,
            PolicyVersionList = policy.Versions.ConvertAll(version => Described(policy, version, withDocument: true)),
        };
    }
}
