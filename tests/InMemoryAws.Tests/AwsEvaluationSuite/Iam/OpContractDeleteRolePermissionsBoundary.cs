// Translated from behavioral/iam/check_op_contract_delete_role_permissions_boundary.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteRolePermissionsBoundary</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteRolePermissionsBoundary
{
    /// <summary>
    /// DeleteRolePermissionsBoundary clears a role's boundary; on a role without one it fails with
    /// NoSuchEntity and the exact "does not have scope" message, and a new Put/Delete cycle still works.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteRolePermissionsBoundary")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-boundrole-");
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = trust });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));

        var boundaryArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";
        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = role, PermissionsBoundary = boundaryArn });
        var fetched = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(
            fetched.PermissionsBoundary.PermissionsBoundaryArn == boundaryArn,
            $"expected boundary {boundaryArn} after Put, got {Py.Repr(fetched.PermissionsBoundary)}");

        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = role });
        var fetchedAfter = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(fetchedAfter.PermissionsBoundary is null, $"expected boundary cleared after Delete, got {Py.Repr(fetchedAfter.PermissionsBoundary)}");

        // Distinct error boundary: role exists but has no boundary set anymore ->
        // NoSuchEntityException on a second delete.
        var (code, codeMsg) = await ClientError(() => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest
        {
            RoleName = role,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for delete with no boundary set, got {Py.Repr(code)}");
        Ensure(codeMsg == $"Principal {fetchedAfter.RoleId} does not have scope", $"unexpected error message {Py.Repr(codeMsg)}");
        var fetchedStillAbsent = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(
            fetchedStillAbsent.PermissionsBoundary is null,
            $"rejected delete must not change state, got {Py.Repr(fetchedStillAbsent.PermissionsBoundary)}");

        // Reusability: the rejected delete must not have bricked the role's boundary slot -
        // the identical Put/Delete cycle succeeds again on the same role.
        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = role, PermissionsBoundary = boundaryArn });
        var refetched = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(
            refetched.PermissionsBoundary.PermissionsBoundaryArn == boundaryArn,
            $"expected boundary re-attachable as {boundaryArn}, got {Py.Repr(refetched.PermissionsBoundary)}");
        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = role });
        var final = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(final.PermissionsBoundary is null, $"expected boundary cleared on the repeat cycle, got {Py.Repr(final.PermissionsBoundary)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
