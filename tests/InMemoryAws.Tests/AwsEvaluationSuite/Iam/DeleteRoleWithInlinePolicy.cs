// Translated from behavioral/iam/check_delete_role_with_inline_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-role-with-inline-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRoleWithInlinePolicy
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly string MinimalPolicyDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetUser",
            ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
        }),
    });

    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeleteRole succeeds on an unencumbered role (positive control); while an inline policy exists on a
    /// role it raises DeleteConflict and both the role and the policy survive; once the inline policy is
    /// removed the identical delete call succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-role-with-inline-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // Positive control: an unencumbered role deletes cleanly, so a target that rejects every
        // DeleteRole cannot be mistaken for one that specifically enforces the inline-policy rule.
        var controlRole = FidelityContext.UniqueName("sim2real-behav-role-ctrl-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = controlRole, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => BestEffortDeleteRole(iam, controlRole));
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = controlRole });
        var controlErr = await ClientError(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = controlRole }));
        Ensure(
            controlErr.ErrorCode == ErrNoSuchEntity,
            $"expected {ErrNoSuchEntity} for the deleted control role, got {Py.Repr(controlErr.ErrorCode)}");
        Ensure(
            controlErr.Message == $"The role with name {controlRole} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(controlErr.Message)}");

        // Break exactly one thing: attach an inline policy, then try the same delete.
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => BestEffortDeleteRole(iam, role));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "blocker", PolicyDocument = MinimalPolicyDocument });
        ctx.OnCleanup(() => BestEffortDeleteRolePolicy(iam, role, "blocker"));

        var conflictErr = await ClientError(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        Ensure(
            conflictErr.ErrorCode == ErrDeleteConflict,
            $"expected {ErrDeleteConflict} while an inline policy exists, got {Py.Repr(conflictErr.ErrorCode)}");
        Ensure(
            conflictErr.Message == "Cannot delete entity, must delete policies first.",
            $"expected the exact DeleteConflict message AWS returns, got {Py.Repr(conflictErr.Message)}");

        // Effect absent: the role and its inline policy both survive the rejected delete.
        var survived = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(survived.RoleName == role, "role should still exist after the rejected delete");
        var remainingPolicies = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = role })).PolicyNames ?? []);
        Ensure(remainingPolicies.Contains("blocker"), "inline policy should still be attached after the rejected delete");

        // Restore, then the identical delete call succeeds.
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "blocker" });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
        var goneErr = await ClientError(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = role }));
        Ensure(
            goneErr.ErrorCode == ErrNoSuchEntity,
            $"expected {ErrNoSuchEntity} after removing the inline policy and deleting, got {Py.Repr(goneErr.ErrorCode)}");
        Ensure(
            goneErr.Message == $"The role with name {survived.RoleName} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(goneErr.Message)}");
    }

    /// <summary>
    /// Call fn(); return its botocore Error dict. An unexpected SUCCESS raises, because an emulator
    /// ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static async Task<AmazonServiceException> ClientError<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
    }

    private static async Task BestEffortDeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != ErrNoSuchEntity)
            {
                throw;
            }
        }
    }

    private static async Task BestEffortDeleteRolePolicy(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != ErrNoSuchEntity)
            {
                throw;
            }
        }
    }
}
