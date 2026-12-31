// Translated from behavioral/iam/check_op_contract_delete_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteRole</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteRole
{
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

    /// <summary>
    /// DeleteRole removes an unencumbered role, and a mutation on the dead id still fails; DeleteConflict
    /// while an inline policy remains, the role survives the rejected delete, and the identical delete
    /// succeeds once the dependent is removed.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteRole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // success path
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(TrustPolicy) });
        Ensure(((await Listed(iam)).Select(r => r.RoleName).ToList()).Contains(roleName), "role_name in [r['RoleName'] for r in _listed(iam)]");
        var resp = await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        Ensure((int)resp.HttpStatusCode == 200, "resp['ResponseMetadata']['HTTPStatusCode'] == 200");
        // substantive state check: the role is actually gone from the account's role list,
        // not merely that the call returned 200
        List<string> remainingNames = (await Listed(iam)).Select(r => r.RoleName).ToList();
        Ensure(!remainingNames.Contains(roleName), "deleted role still present in ListRoles");
        var (code, codeMsg) = await ClientError(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        Ensure(code == "NoSuchEntity", $"expected role gone, got {code}");
        Ensure(codeMsg == $"The role with name {roleName} cannot be found.", $"unexpected error message {Py.Repr(codeMsg)}");
        // a mutation on the dead id must also fail, not merely a read
        var (mutationCode, mutationCodeMsg) = await ClientError(() => iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest
        {
            RoleName = roleName,
            PolicyDocument = Dumps(TrustPolicy),
        }));
        Ensure(mutationCode == "NoSuchEntity", $"mutating a deleted role should fail NoSuchEntity, got {mutationCode}");
        Ensure(mutationCodeMsg == $"The role with name {roleName} cannot be found.", $"unexpected error message {Py.Repr(mutationCodeMsg)}");

        // error boundary: role with an inline policy still attached cannot be deleted
        var conflictRole = FidelityContext.UniqueName("sim2real-behav-role-conflict-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = conflictRole, AssumeRolePolicyDocument = Dumps(TrustPolicy) });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = conflictRole,
            PolicyName = "inline",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
            }),
        });

        async Task Cleanup()
        {
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = conflictRole, PolicyName = "inline" });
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
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = conflictRole });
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

        var (conflictCode, conflictCodeMsg) = await ClientError(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = conflictRole }));
        Ensure(conflictCode == "DeleteConflict", $"expected DeleteConflict, got {conflictCode}");
        Ensure(conflictCodeMsg == "Cannot delete entity, must delete policies first.", $"unexpected error message {Py.Repr(conflictCodeMsg)}");
        // effect-absent: the rejected delete must not have removed the role
        var survived = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = conflictRole })).Role;
        Ensure(survived.RoleName == conflictRole, "role should survive a rejected delete");

        // restore: once the dependent is gone, the identical delete call succeeds
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = conflictRole, PolicyName = "inline" });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = conflictRole });
        var (restoredCode, restoredCodeMsg) = await ClientError(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = conflictRole }));
        Ensure(restoredCode == "NoSuchEntity", $"expected role gone after restore+delete, got {restoredCode}");
        Ensure(restoredCodeMsg == $"The role with name {conflictRole} cannot be found.", $"unexpected error message {Py.Repr(restoredCodeMsg)}");
        // and a second delete on that now-dead id fails too
        var (redeleteCode, redeleteCodeMsg) = await ClientError(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = conflictRole }));
        Ensure(redeleteCode == "NoSuchEntity", $"double-delete on dead role should fail NoSuchEntity, got {redeleteCode}");
        Ensure(redeleteCodeMsg == $"The role with name {conflictRole} cannot be found.", $"unexpected error message {Py.Repr(redeleteCodeMsg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// Every item an IAM listing returns, across all pages.
    /// </summary>
    private static async Task<List<Role>> Listed(AmazonIdentityManagementServiceClient iam)
    {
        var found = new List<Role>();
        await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest()).Responses)
        {
            foreach (var item in (page.Roles ?? []))
            {
                found.Add(item);
            }
        }

        return found;
    }
}
