// Translated from behavioral/iam/check_delete_policy_conflict_while_attached_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-policy-conflict-while-attached-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletePolicyConflictWhileAttachedRejected
{
    private const string Check = "delete-policy-conflict-while-attached-rejected";

    /// <summary>
    /// A customer-managed policy that is still attached to a role cannot be deleted
    /// (DeleteConflictException); the policy remains attached and intact until it is detached, at which
    /// point the same delete succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-policy-conflict-while-attached-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        var policyName = FidelityContext.UniqueName("sim2real-behav-policy-");

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
            }),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }), "NoSuchEntity"));

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn }),
            "NoSuchEntity"));

        // Break exactly one thing: try to delete a policy that is still attached.
        var (code, message) = await Error(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));
        Ensure(code == "DeleteConflict", $"expected DeleteConflict deleting an attached policy, got {Py.Repr(code)}");
        var expected = "Cannot delete a policy attached to entities.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        // Effect absent: the policy still exists, and is still attached to the role.
        var stillThere = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy;
        Ensure(stillThere.Arn == policyArn, $"policy {policyArn} must still exist after the rejected delete, got {Py.Repr(stillThere)}");
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []);
        Ensure(
            attached.Any(p => p.PolicyArn == policyArn),
            $"policy {policyArn} must remain attached to {roleName} after the rejected delete, got {Py.Repr(attached)}");

        // Restore: once detached, the identical delete call now succeeds.
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn });
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });
        var (finalCode, finalMessage) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn }));
        Ensure(finalCode == "NoSuchEntity", $"expected the policy to be gone after detach+delete, got {Py.Repr(finalCode)}");
        var expectedGone = $"Policy {policyArn} was not found.";
        Ensure(finalMessage == expectedGone, $"expected message {Py.Repr(expectedGone)}, got {Py.Repr(finalMessage)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
