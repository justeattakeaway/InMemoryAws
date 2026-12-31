// Translated from behavioral/iam/check_op_contract_delete_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deletePolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeletePolicy
{
    private const string Check = "op-contract-deletePolicy";

    private static readonly JsonNode? TrustPolicy = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };
    private static readonly JsonNode? PermissionsDoc = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    };

    /// <summary>
    /// DeletePolicy removes an unattached managed policy, and a re-delete of the same now-dead ARN also
    /// fails; DeleteConflict while still attached, the policy stays intact and attached until detached, at
    /// which point the identical delete call succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deletePolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // success path
        var policyName = FidelityContext.UniqueName("sim2real-behav-pol-");
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(PermissionsDoc),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        var resp = await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        Ensure((int)resp.HttpStatusCode == 200, $"expected DeletePolicy to return HTTP 200, got {(int)resp.HttpStatusCode}");
        var (code, message) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn }));
        Ensure(code == "NoSuchEntity", $"expected policy gone, got {code}");
        var expectedGone = $"Policy {arn} was not found.";
        Ensure(message == expectedGone, $"expected message {Py.Repr(expectedGone)}, got {Py.Repr(message)}");
        // a mutation on the now-dead id fails too, not just the read
        var (redeleteCode, redeleteMessage) = await Error(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        Ensure(redeleteCode == "NoSuchEntity", $"expected re-delete of an already-gone policy to fail NoSuchEntity, got {redeleteCode}");
        var expectedRedelete = $"Policy {arn} was not found.";
        Ensure(redeleteMessage == expectedRedelete, $"expected message {Py.Repr(expectedRedelete)}, got {Py.Repr(redeleteMessage)}");

        // error boundary: policy still attached to a role cannot be deleted
        var conflictName = FidelityContext.UniqueName("sim2real-behav-pol-conflict-");
        var conflictArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = conflictName,
            PolicyDocument = Dumps(PermissionsDoc),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-for-pol-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustPolicy),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = conflictArn });

        async Task Cleanup()
        {
            try
            {
                await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = conflictArn });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            try
            {
                await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = conflictArn });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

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

        ctx.OnCleanup(Cleanup);

        var (conflictCode, conflictMessage) = await Error(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = conflictArn }));
        Ensure(conflictCode == "DeleteConflict", $"expected DeleteConflict, got {conflictCode}");
        var expectedConflict = "Cannot delete a policy attached to entities.";
        Ensure(conflictMessage == expectedConflict, $"expected message {Py.Repr(expectedConflict)}, got {Py.Repr(conflictMessage)}");

        // effect absent: the refused delete left the policy intact and still attached
        var stillThere = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = conflictArn })).Policy;
        Ensure(stillThere.Arn == conflictArn, $"expected the refused delete to leave the policy in place, got {Py.Repr(stillThere)}");
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []);
        Ensure(
            attached.Any(p => p.PolicyArn == conflictArn),
            $"expected {conflictArn} to remain attached to {roleName} after the refused delete, got {Py.Repr(attached)}");

        // restore: once detached, the identical delete call now succeeds
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = conflictArn });
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = conflictArn });
        var (restoredCode, restoredMessage) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = conflictArn }));
        Ensure(
            restoredCode == "NoSuchEntity",
            $"expected the identical delete to succeed once detached, but the policy is still readable (get_policy did not fail NoSuchEntity: {restoredCode})");
        var expectedRestored = $"Policy {conflictArn} was not found.";
        Ensure(restoredMessage == expectedRestored, $"expected message {Py.Repr(expectedRestored)}, got {Py.Repr(restoredMessage)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
