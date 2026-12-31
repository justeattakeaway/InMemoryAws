// Translated from behavioral/iam/check_role_permissions_boundary_invalid_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-permissions-boundary-invalid-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RolePermissionsBoundaryInvalidArnRejected
{
    private const string Check = "role-permissions-boundary-invalid-arn-rejected";

    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private const string ValidBoundaryArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// PutRolePermissionsBoundary rejects a PermissionsBoundary ARN that does not exist with NoSuchEntity
    /// and leaves the role's boundary state untouched; the same call with a real managed-policy ARN
    /// (positive control) succeeds and is visible on GetRole.
    /// </summary>
    [Test]
    [DisplayName("iam.role-permissions-boundary-invalid-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-badboundaryrole-");

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var callerAccount = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var bogusArn = $"arn:aws:iam::{callerAccount}:policy/sim2real-does-not-exist-{roleName}";

        var (code, message) = await Error(() => iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = bogusArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a nonexistent boundary ARN, got {Py.Repr(code)}");
        var want = $"Scope ARN: {bogusArn} does not exist or is not attachable.";
        Ensure(message == want, $"NoSuchEntity message: expected {Py.Repr(want)}, got {Py.Repr(message)}");

        // the rejected call must not have mutated the role
        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            role.PermissionsBoundary is null,
            $"rejected PutRolePermissionsBoundary must not set a boundary, got {Py.Repr(role.PermissionsBoundary)}");

        // positive control: the identical call with a real managed policy ARN succeeds
        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = ValidBoundaryArn,
        });
        ctx.OnCleanup(() => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }));
        var role2 = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        var actualBoundaryArn = role2.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualBoundaryArn == ValidBoundaryArn,
            $"expected the positive-control policy {Py.Repr(ValidBoundaryArn)} reflected as the role's boundary on an independent GetRole, got {Py.Repr(actualBoundaryArn)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises, because an
    /// over-permissive target accepting what real AWS rejects is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected NoSuchEntity, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
