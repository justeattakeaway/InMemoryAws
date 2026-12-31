// Translated from behavioral/iam/check_put_role_permissions_boundary_overwrite_replaces_previous_boundary.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-role-permissions-boundary-overwrite-replaces-previous-boundary</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRolePermissionsBoundaryOverwriteReplacesPreviousBoundary
{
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

    /// <summary>
    /// A second PutRolePermissionsBoundary call replaces the boundary wholesale: GetRole reflects only the
    /// new policy, never the two together.
    /// </summary>
    [Test]
    [DisplayName("iam.put-role-permissions-boundary-overwrite-replaces-previous-boundary")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-boundaryswap-");

        var firstDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        });
        var secondDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:GetQueueUrl", ["Resource"] = "*" }),
        });
        var firstName = FidelityContext.UniqueName("sim2real-behav-boundary-first-");
        var secondName = FidelityContext.UniqueName("sim2real-behav-boundary-second-");

        var firstArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = firstName, PolicyDocument = firstDoc })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = firstArn }));
        var secondArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = secondName, PolicyDocument = secondDoc })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = secondArn }));

        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustPolicy });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = roleName, PermissionsBoundary = firstArn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }),
            "NoSuchEntity"));

        var afterFirst = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(afterFirst == firstArn, $"expected the first boundary {Py.Repr(firstArn)} on an independent GetRole, got {Py.Repr(afterFirst)}");

        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = roleName, PermissionsBoundary = secondArn });

        var afterSecond = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.PermissionsBoundary;
        Ensure(
            afterSecond.PermissionsBoundaryArn == secondArn,
            $"expected the overwrite to replace the boundary with {Py.Repr(secondArn)}, got {Py.Repr(afterSecond.PermissionsBoundaryArn)}");
        Ensure(
            afterSecond.PermissionsBoundaryType.Value == "Policy",
            $"expected PermissionsBoundaryType 'Policy' after the overwrite, got {Py.Repr(afterSecond.PermissionsBoundaryType.Value)}");

        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName });
        var cleared = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(cleared.PermissionsBoundary is null, $"expected no boundary after delete, got {Py.Repr(cleared.PermissionsBoundary)}");
    }
}
