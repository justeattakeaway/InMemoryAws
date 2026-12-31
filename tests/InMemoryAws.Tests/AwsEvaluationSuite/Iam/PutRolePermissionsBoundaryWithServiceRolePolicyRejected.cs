// Translated from behavioral/iam/check_put_role_permissions_boundary_with_service_role_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-role-permissions-boundary-with-service-role-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRolePermissionsBoundaryWithServiceRolePolicyRejected
{
    // A real AWS managed policy that is scoped exclusively to a service-linked role and is not
    // eligible to be attached to arbitrary roles or used as a permissions boundary.
    private const string ServiceRolePolicyArn = "arn:aws:iam::aws:policy/aws-service-role/AmazonEKSServiceRolePolicy";

    // An ordinary attachable AWS managed policy, used as the positive control: without it, a target
    // that unconditionally rejects every PutRolePermissionsBoundary call would pass this check too.
    private const string AttachablePolicyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// PutRolePermissionsBoundary with an AWS service-role-only policy fails with PolicyNotAttachable and
    /// the exact message and leaves the role's attachable boundary, set first, in place.
    /// </summary>
    [Test]
    [DisplayName("iam.put-role-permissions-boundary-with-service-role-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-boundaryreject-");
        var trustPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = trustPolicy,
            Tags = [new Tag { Key = "sim2real", Value = "put-role-permissions-boundary-with-service-role-policy-rejected" }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        // Positive control: an ordinary attachable managed policy is accepted as a boundary.
        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = AttachablePolicyArn,
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }),
            "NoSuchEntity"));
        var before = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        var beforeArn = before.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            beforeArn == AttachablePolicyArn,
            $"expected the attachable positive-control policy {Py.Repr(AttachablePolicyArn)} reflected as the role's boundary on an independent GetRole, got {Py.Repr(beforeArn)}");

        var (code, message) = await ErrorCode(() => iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = ServiceRolePolicyArn,
        }));
        Ensure(code == "PolicyNotAttachable", $"expected PolicyNotAttachable, got {Py.Repr(code)}");
        Ensure(message == "Cannot attach AWS reserved policy to an IAM role.", message);

        var after = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        var afterArn = after.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            afterArn == AttachablePolicyArn,
            $"rejected PutRolePermissionsBoundary must leave the existing boundary {Py.Repr(AttachablePolicyArn)} untouched, got {Py.Repr(afterArn)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises, because an
    /// over-permissive target accepting what real AWS rejects is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected PolicyNotAttachable, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
