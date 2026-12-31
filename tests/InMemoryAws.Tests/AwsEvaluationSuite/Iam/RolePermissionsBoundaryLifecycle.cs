// Translated from behavioral/iam/check_role_permissions_boundary_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-permissions-boundary-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class RolePermissionsBoundaryLifecycle
{
    /// <summary>
    /// A role's permissions boundary attaches, is reflected on GetRole, and clears on delete.
    /// </summary>
    [Test]
    [DisplayName("iam.role-permissions-boundary-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-boundaryrole-");
        var policyName = FidelityContext.UniqueName("sim2real-behav-boundarypolicy-");

        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trustPolicy) });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        JsonNode? boundaryDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        };
        var boundaryArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = policyName, PolicyDocument = Dumps(boundaryDoc) })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = boundaryArn }));

        var got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.PermissionsBoundary is null, $"freshly created role must not report a boundary, got {Py.Repr(got.PermissionsBoundary)}");

        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = roleName, PermissionsBoundary = boundaryArn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }),
            "NoSuchEntity"));

        got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            got.PermissionsBoundary.PermissionsBoundaryArn == boundaryArn,
            $"expected PermissionsBoundaryArn {Py.Repr(boundaryArn)}, got {Py.Repr(got.PermissionsBoundary)}");
        Ensure(
            got.PermissionsBoundary.PermissionsBoundaryType.Value == "Policy",
            $"expected PermissionsBoundaryType 'Policy', got {Py.Repr(got.PermissionsBoundary.PermissionsBoundaryType?.Value)}");

        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName });

        got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.PermissionsBoundary is null, $"expected boundary gone after delete, got {Py.Repr(got.PermissionsBoundary)}");
    }
}
