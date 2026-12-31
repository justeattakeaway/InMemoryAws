// Translated from behavioral/iam/check_role_delete_with_attached_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-delete-with-attached-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleDeleteWithAttachedPolicyRejected
{
    private const string Check = "role-delete-with-attached-policy-rejected";

    private const string TrustPolicy = "{\"Version\": \"2012-10-17\", \"Statement\": [{\"Effect\": \"Allow\", \"Principal\": {\"Service\": \"ec2.amazonaws.com\"}, \"Action\": \"sts:AssumeRole\"}]}";
    private const string ManagedPolicyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// DeleteRole must be rejected with DeleteConflict while a managed policy is still attached to the
    /// role, and the identical DeleteRole call must succeed once that policy is detached.
    /// </summary>
    [Test]
    [DisplayName("iam.role-delete-with-attached-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-roledelconflict-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = [new Tag { Key = "sim2real-check", Value = Check }],
        });
        ctx.OnCleanup(() => BestEffortDeleteRole(iam, roleName));

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = ManagedPolicyArn });
        ctx.OnCleanup(() => BestEffortDetach(iam, roleName, ManagedPolicyArn));

        var (code, message) = await ExpectError(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        Ensure(code == "DeleteConflict", $"expected DeleteConflict while a policy is attached, got {code}");
        var want = "Cannot delete entity, must detach all policies first.";
        Ensure(message == want, $"DeleteConflict message: expected {Py.Repr(want)}, got {Py.Repr(message)}");

        // role and the attachment must still be intact since the delete was rejected
        var got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.RoleName == roleName, "got['RoleName'] == role_name");

        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(attached.Contains(ManagedPolicyArn), $"expected {ManagedPolicyArn} still attached after the rejected delete, got {Py.Repr(attached)}");

        // once the blocking policy is detached, the identical DeleteRole call succeeds
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = ManagedPolicyArn });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        var (goneCode, goneMessage) = await ExpectError(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        Ensure(goneCode == "NoSuchEntity", $"expected role gone after delete, got {goneCode}");
        want = $"The role with name {roleName} cannot be found.";
        Ensure(goneMessage == want, $"NoSuchEntity message: expected {Py.Repr(want)}, got {Py.Repr(goneMessage)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises, because an
    /// emulator ACCEPTING a call real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> ExpectError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it succeeded and returned {Py.Repr(result)}");

    private static async Task BestEffortDeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static async Task BestEffortDetach(AmazonIdentityManagementServiceClient iam, string roleName, string policyArn)
    {
        try
        {
            await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
