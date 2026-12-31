// Translated from behavioral/iam/check_invalid_policy_arn_on_attach_detach_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.invalid-policy-arn-on-attach-detach-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class InvalidPolicyArnOnAttachDetachRejected
{
    private static readonly string TrustPolicyEc2 = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    // Not ARN-shaped at all, so IAM's ARN-pattern validation fails before any policy-existence check.
    private const string MalformedPolicyArn = "not-a-valid-policy-arn";
    // AWS words the refusal differently on the attach and the detach side.
    private const string AttachMalformedMessage = $"ARN {MalformedPolicyArn} is not valid.";
    private const string DetachMalformedMessage = "Invalid ARN:  Could not be parsed!";

    // Always-present AWS managed policy, used as the positive control.
    private const string ValidPolicyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// Attach/Detach{User,Group,Role}Policy reject a malformed PolicyArn with ValidationError and AWS's
    /// exact messages, leaving nothing attached; a real managed-policy ARN then attaches and detaches
    /// cleanly on all three principal types.
    /// </summary>
    [Test]
    [DisplayName("iam.invalid-policy-arn-on-attach-detach-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var groupName = FidelityContext.UniqueName("sim2real-behav-group-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustPolicyEc2 });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        List<(string, Func<Task<Amazon.Runtime.AmazonWebServiceResponse>>)> attachCases = 
        [
            ("AttachUserPolicy", async () => await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest
            {
                UserName = userName,
                PolicyArn = MalformedPolicyArn,
            })),
            ("AttachGroupPolicy", async () => await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest
            {
                GroupName = groupName,
                PolicyArn = MalformedPolicyArn,
            })),
            ("AttachRolePolicy", async () => await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest
            {
                RoleName = roleName,
                PolicyArn = MalformedPolicyArn,
            })),
        ];

        string message = "";
        string code = "";
        foreach (var (opName, fn) in attachCases)
        {
            (code, message) = await ErrCode(fn);
            Ensure(code == "ValidationError", $"{opName}: expected ValidationError for a malformed ARN, got {code}");
            Ensure(
                message == AttachMalformedMessage,
                $"{opName}: expected AWS's exact message {Py.Repr(AttachMalformedMessage)} for a malformed ARN, got {Py.Repr(message)}");
        }

        List<(string, Func<Task<Amazon.Runtime.AmazonWebServiceResponse>>)> detachCases = 
        [
            ("DetachUserPolicy", async () => await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest
            {
                UserName = userName,
                PolicyArn = MalformedPolicyArn,
            })),
            ("DetachGroupPolicy", async () => await iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest
            {
                GroupName = groupName,
                PolicyArn = MalformedPolicyArn,
            })),
            ("DetachRolePolicy", async () => await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest
            {
                RoleName = roleName,
                PolicyArn = MalformedPolicyArn,
            })),
        ];

        foreach (var (opName, fn) in detachCases)
        {
            (code, message) = await ErrCode(fn);
            Ensure(code == "ValidationError", $"{opName}: expected ValidationError for a malformed ARN, got {code}");
            Ensure(
                message == DetachMalformedMessage,
                $"{opName}: expected AWS's exact message {Py.Repr(DetachMalformedMessage)} for a malformed ARN, got {Py.Repr(message)}");
        }

        Ensure(
            Py.Equal(
                ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "iam.list_attached_user_policies(UserName=user_name)['AttachedPolicies'] == []");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "iam.list_attached_group_policies(GroupName=group_name)['AttachedPolicies'] == []");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "iam.list_attached_role_policies(RoleName=role_name)['AttachedPolicies'] == []");

        // Positive control: the same calls with a real ARN succeed, so the rejections are ARN-specific.
        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = userName, PolicyArn = ValidPolicyArn });
        var attached = ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Contains(ValidPolicyArn), $"positive control: {ValidPolicyArn} not attached to user, saw {Py.Repr(attached)}");
        await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = ValidPolicyArn });

        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = groupName, PolicyArn = ValidPolicyArn });
        attached = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Contains(ValidPolicyArn), $"positive control: {ValidPolicyArn} not attached to group, saw {Py.Repr(attached)}");
        await iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = groupName, PolicyArn = ValidPolicyArn });

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = ValidPolicyArn });
        attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Contains(ValidPolicyArn), $"positive control: {ValidPolicyArn} not attached to role, saw {Py.Repr(attached)}");
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = ValidPolicyArn });

        Ensure(
            Py.Equal(
                ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "iam.list_attached_user_policies(UserName=user_name)['AttachedPolicies'] == []");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "iam.list_attached_group_policies(GroupName=group_name)['AttachedPolicies'] == []");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "iam.list_attached_role_policies(RoleName=role_name)['AttachedPolicies'] == []");
    }

    /// <summary>
    /// Call fn(); return its `(code, message)`. An unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> ErrCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected rejection for a malformed ARN, but the call SUCCEEDED: {Py.Repr(result)}");
}
