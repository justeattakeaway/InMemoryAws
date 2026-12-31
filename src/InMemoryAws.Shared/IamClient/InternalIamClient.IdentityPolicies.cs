using InMemoryAws.Iam;
using InMemoryAws.Iam.Model;

namespace InMemoryAws;

/// <summary>The policies of users, groups and roles: written into them, and attached to them. All three share one behaviour.</summary>
internal sealed partial class InternalIamClient
{
    private const int MaxAttachedPolicies = 10;

    public override PutUserPolicyResponse PutUserPolicy(PutUserPolicyRequest request)
    {
        PutInline(Modifiable(User("PutUserPolicy", request.UserName!)), request.PolicyName!, request.PolicyDocument!);
        return new PutUserPolicyResponse();
    }

    public override GetUserPolicyResponse GetUserPolicy(GetUserPolicyRequest request)
    {
        var user = User("GetUserPolicy", request.UserName!);
        var policy = Inline(user, request.PolicyName!);
        return new GetUserPolicyResponse { UserName = user.Name, PolicyName = request.PolicyName, PolicyDocument = Encoded(policy.Document) };
    }

    public override ListUserPoliciesResponse ListUserPolicies(ListUserPoliciesRequest request)
    {
        var (names, marker) = InlineNames(User("ListUserPolicies", request.UserName!), request.Marker, request.MaxItems);
        return new ListUserPoliciesResponse { PolicyNames = names, IsTruncated = marker is not null, Marker = marker };
    }

    public override DeleteUserPolicyResponse DeleteUserPolicy(DeleteUserPolicyRequest request)
    {
        var user = Modifiable(User("DeleteUserPolicy", request.UserName!));
        user.InlinePolicies.Remove(IamStore.Key(Inline(user, request.PolicyName!).Name));
        return new DeleteUserPolicyResponse();
    }

    public override AttachUserPolicyResponse AttachUserPolicy(AttachUserPolicyRequest request)
    {
        CheckPolicyArn(request.PolicyArn!, attaching: true);
        Attach(User("AttachUserPolicy", request.UserName!, Attaches(request.PolicyArn!)), request.PolicyArn!);
        return new AttachUserPolicyResponse();
    }

    public override DetachUserPolicyResponse DetachUserPolicy(DetachUserPolicyRequest request)
    {
        CheckPolicyArn(request.PolicyArn!);
        Detach(User("DetachUserPolicy", request.UserName!, Attaches(request.PolicyArn!)), request.PolicyArn!);
        return new DetachUserPolicyResponse();
    }

    public override ListAttachedUserPoliciesResponse ListAttachedUserPolicies(ListAttachedUserPoliciesRequest request)
    {
        var (policies, marker) = Attached(User("ListAttachedUserPolicies", request.UserName!), request.PathPrefix, request.Marker, request.MaxItems);
        return new ListAttachedUserPoliciesResponse { AttachedPolicies = policies, IsTruncated = marker is not null, Marker = marker };
    }

    public override PutGroupPolicyResponse PutGroupPolicy(PutGroupPolicyRequest request)
    {
        PutInline(Modifiable(Group("PutGroupPolicy", request.GroupName!)), request.PolicyName!, request.PolicyDocument!);
        return new PutGroupPolicyResponse();
    }

    public override GetGroupPolicyResponse GetGroupPolicy(GetGroupPolicyRequest request)
    {
        var group = Group("GetGroupPolicy", request.GroupName!);
        var policy = Inline(group, request.PolicyName!);
        return new GetGroupPolicyResponse { GroupName = group.Name, PolicyName = request.PolicyName, PolicyDocument = Encoded(policy.Document) };
    }

    public override ListGroupPoliciesResponse ListGroupPolicies(ListGroupPoliciesRequest request)
    {
        var (names, marker) = InlineNames(Group("ListGroupPolicies", request.GroupName!), request.Marker, request.MaxItems);
        return new ListGroupPoliciesResponse { PolicyNames = names, IsTruncated = marker is not null, Marker = marker };
    }

    public override DeleteGroupPolicyResponse DeleteGroupPolicy(DeleteGroupPolicyRequest request)
    {
        var group = Modifiable(Group("DeleteGroupPolicy", request.GroupName!));
        group.InlinePolicies.Remove(IamStore.Key(Inline(group, request.PolicyName!).Name));
        return new DeleteGroupPolicyResponse();
    }

    public override AttachGroupPolicyResponse AttachGroupPolicy(AttachGroupPolicyRequest request)
    {
        CheckPolicyArn(request.PolicyArn!, attaching: true);
        Attach(Group("AttachGroupPolicy", request.GroupName!, Attaches(request.PolicyArn!)), request.PolicyArn!);
        return new AttachGroupPolicyResponse();
    }

    public override DetachGroupPolicyResponse DetachGroupPolicy(DetachGroupPolicyRequest request)
    {
        CheckPolicyArn(request.PolicyArn!);
        Detach(Group("DetachGroupPolicy", request.GroupName!, Attaches(request.PolicyArn!)), request.PolicyArn!);
        return new DetachGroupPolicyResponse();
    }

    public override ListAttachedGroupPoliciesResponse ListAttachedGroupPolicies(ListAttachedGroupPoliciesRequest request)
    {
        var (policies, marker) = Attached(Group("ListAttachedGroupPolicies", request.GroupName!), request.PathPrefix, request.Marker, request.MaxItems);
        return new ListAttachedGroupPoliciesResponse { AttachedPolicies = policies, IsTruncated = marker is not null, Marker = marker };
    }

    public override PutRolePolicyResponse PutRolePolicy(PutRolePolicyRequest request)
    {
        PutInline(Modifiable(Role("PutRolePolicy", request.RoleName!)), request.PolicyName!, request.PolicyDocument!);
        return new PutRolePolicyResponse();
    }

    public override GetRolePolicyResponse GetRolePolicy(GetRolePolicyRequest request)
    {
        var role = Role("GetRolePolicy", request.RoleName!);
        var policy = Inline(role, request.PolicyName!);
        return new GetRolePolicyResponse { RoleName = role.Name, PolicyName = request.PolicyName, PolicyDocument = Encoded(policy.Document) };
    }

    public override ListRolePoliciesResponse ListRolePolicies(ListRolePoliciesRequest request)
    {
        var (names, marker) = InlineNames(Role("ListRolePolicies", request.RoleName!), request.Marker, request.MaxItems);
        return new ListRolePoliciesResponse { PolicyNames = names, IsTruncated = marker is not null, Marker = marker };
    }

    public override DeleteRolePolicyResponse DeleteRolePolicy(DeleteRolePolicyRequest request)
    {
        var role = Modifiable(Role("DeleteRolePolicy", request.RoleName!));
        role.InlinePolicies.Remove(IamStore.Key(Inline(role, request.PolicyName!).Name));
        return new DeleteRolePolicyResponse();
    }

    public override AttachRolePolicyResponse AttachRolePolicy(AttachRolePolicyRequest request)
    {
        CheckPolicyArn(request.PolicyArn!, attaching: true);
        Attach(Role("AttachRolePolicy", request.RoleName!, Attaches(request.PolicyArn!)), request.PolicyArn!);
        return new AttachRolePolicyResponse();
    }

    public override DetachRolePolicyResponse DetachRolePolicy(DetachRolePolicyRequest request)
    {
        CheckPolicyArn(request.PolicyArn!);
        Detach(Role("DetachRolePolicy", request.RoleName!, Attaches(request.PolicyArn!)), request.PolicyArn!);
        return new DetachRolePolicyResponse();
    }

    public override ListAttachedRolePoliciesResponse ListAttachedRolePolicies(ListAttachedRolePoliciesRequest request)
    {
        var (policies, marker) = Attached(Role("ListAttachedRolePolicies", request.RoleName!), request.PathPrefix, request.Marker, request.MaxItems);
        return new ListAttachedRolePoliciesResponse { AttachedPolicies = policies, IsTruncated = marker is not null, Marker = marker };
    }

    private static Action<IamRequestContext> Attaches(string policyArn) => request => request.Set("iam:PolicyARN", policyArn);

    /// <summary>The identity, refused if it is a role only AWS may change.</summary>
    private static T Modifiable<T>(T identity)
        where T : IamIdentity
    {
        if (identity is IamRole role)
        {
            CheckModifiable(role);
        }

        return identity;
    }

    private static void PutInline(IamIdentity identity, string name, string document)
    {
        IamPolicyValidation.CheckInline(document);
        var key = IamStore.Key(name);
        var quota = identity switch
        {
            IamUser => 2048,
            IamGroup => 5120,
            _ => 10240,
        };
        if (SizeOf(document) + identity.InlinePolicies.Where(p => p.Key != key).Sum(p => SizeOf(p.Value.Document.Text)) > quota)
        {
            throw IamErrors.LimitExceeded(
                $"Maximum policy size of {quota.ToString(CultureInfo.InvariantCulture)} bytes exceeded for {identity.Kind} {identity.Name}");
        }

        identity.InlinePolicies[key] = new IamInlinePolicy(name, IamPolicyDocument.Parse(document));
    }

    private static IamInlinePolicy Inline(IamIdentity identity, string name) =>
        identity.InlinePolicies.TryGetValue(IamStore.Key(name), out var policy)
            ? policy
            : throw IamErrors.NoSuchEntity($"The {identity.Kind} policy with name {name} cannot be found.");

    private static (List<string> Names, string? Marker) InlineNames(IamIdentity identity, string? marker, int? maxItems) =>
        Page(identity.InlinePolicies.Select(p => new KeyValuePair<string, string>(p.Key, p.Value.Name)), marker, maxItems, identity.Kind + "-policies");

    private void Attach(IamIdentity identity, string arn)
    {
        Modifiable(identity);
        var policy = _store.FindPolicy(arn) ?? throw IamErrors.NoSuchEntity($"Policy {arn} does not exist or is not attachable.");
        CheckAttachable(policy, identity.Kind);
        if (identity.AttachedPolicies.Exists(attached => SamePolicy(attached, arn)))
        {
            return;
        }

        CheckQuota(
            identity.AttachedPolicies.Count,
            identity switch
            {
                IamUser => "PoliciesPerUser",
                IamGroup => "PoliciesPerGroup",
                _ => "PoliciesPerRole",
            },
            MaxAttachedPolicies);
        identity.AttachedPolicies.Add(policy.Arn);
    }

    /// <summary>Some of AWS's policies are for the roles of its own services alone.</summary>
    private static void CheckAttachable(IamManagedPolicy policy, string kind)
    {
        if (!policy.IsAttachable || policy.Path.StartsWith("/aws-service-role/", StringComparison.Ordinal))
        {
            throw IamErrors.PolicyNotAttachable($"Cannot attach AWS reserved policy to an IAM {kind}.");
        }
    }

    private static void Detach(IamIdentity identity, string arn)
    {
        Modifiable(identity);
        if (identity.AttachedPolicies.RemoveAll(attached => SamePolicy(attached, arn)) == 0)
        {
            throw IamErrors.NoSuchEntity($"Policy {arn} was not found.");
        }
    }

    private (List<AttachedPolicy> Policies, string? Marker) Attached(IamIdentity identity, string? pathPrefix, string? marker, int? maxItems)
    {
        var policies = AttachedTo(identity)
            .Where(policy => _store.FindPolicy(policy.PolicyArn!)!.Path.StartsWith(PathOf(pathPrefix), StringComparison.Ordinal))
            .ToList();
        try
        {
            return PageInOrder(policies, marker, maxItems, identity.Kind + "-attached");
        }
        catch (AwsServiceException refused) when (refused.Message == InvalidMarker)
        {
            // These listings alone answer an unknown marker with another code.
            throw IamErrors.InvalidInput(InvalidMarker);
        }
    }

    private List<AttachedPolicy> AttachedTo(IamIdentity identity) =>
        identity.AttachedPolicies.ConvertAll(arn => new AttachedPolicy { PolicyName = _store.FindPolicy(arn)!.Name, PolicyArn = arn });

    /// <summary>An identity can be deleted only once nothing is attached to it or written into it.</summary>
    private static void CheckNoPolicies(IamIdentity identity)
    {
        // Of the two, a group is refused for its inline policies first, a user or role for its attached ones.
        if (identity.InlinePolicies.Count > 0 && (identity is IamGroup || identity.AttachedPolicies.Count == 0))
        {
            throw IamErrors.DeleteConflict("Cannot delete entity, must delete policies first.");
        }

        if (identity.AttachedPolicies.Count > 0)
        {
            throw IamErrors.DeleteConflict("Cannot delete entity, must detach all policies first.");
        }
    }
}
