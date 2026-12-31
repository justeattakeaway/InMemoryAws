// Translated from behavioral/iam/check_put_role_permissions_boundary_non_attachable_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-role-permissions-boundary-non-attachable-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRolePermissionsBoundaryNonAttachableRejected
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

    private const string ReadonlyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// PutRolePermissionsBoundary rejects a non-attachable AWS managed policy ARN with
    /// PolicyNotAttachableException and leaves the role's boundary untouched, while an attachable policy
    /// ARN (positive control) succeeds and is reflected on GetRole.
    /// </summary>
    [Test]
    [DisplayName("iam.put-role-permissions-boundary-non-attachable-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Json(TrustPolicy?.DeepClone()),
            Tags = [new Tag { Key = "sim2real", Value = "put-role-permissions-boundary-non-attachable-rejected" }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var nonAttachableArn = await FindNonAttachableAwsPolicyArn(ctx);

        if (nonAttachableArn is null)
        {
            throw Fail("no non-attachable AWS managed policy discoverable in this partition");
        }

        // Baseline: role has no permissions boundary yet.
        var roleBefore = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            roleBefore.PermissionsBoundary is null,
            $"expected no PermissionsBoundary on a fresh role, got {Py.Repr(roleBefore.PermissionsBoundary)}");

        var (code, message) = await ErrorCode(() => iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = nonAttachableArn,
        }));
        Ensure(code == "PolicyNotAttachable", $"expected PolicyNotAttachable, got {Py.Repr(code)}");
        Ensure(message == "Cannot attach AWS reserved policy to an IAM role.", message);

        // The rejected call must not have mutated the role.
        var roleAfterReject = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            roleAfterReject.PermissionsBoundary is null,
            $"rejected PutRolePermissionsBoundary must not set a boundary, got {Py.Repr(roleAfterReject.PermissionsBoundary)}");

        // Positive control: an attachable AWS managed policy is accepted as a boundary.
        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = roleName, PermissionsBoundary = ReadonlyArn });
        ctx.OnCleanup(() => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }));
        var roleWithBoundary = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        var actualBoundaryArn = roleWithBoundary.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualBoundaryArn == ReadonlyArn,
            $"expected the attachable positive-control policy {Py.Repr(ReadonlyArn)} reflected as the role's boundary on an independent GetRole, got {Py.Repr(actualBoundaryArn)}");
    }

    private static string Json(JsonNode? doc)
    {
        return Dumps(doc);
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises, because an
    /// over-permissive target accepting what real AWS rejects is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected PolicyNotAttachable, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// Locate an AWS-managed policy that PutRolePermissionsBoundary rejects with PolicyNotAttachable: the
    /// internal policies reserved for service-linked roles, which live exclusively under the reserved
    /// "/aws-service-role/" path. These policies are rejected with PolicyNotAttachable / "Cannot attach AWS
    /// reserved policy to an IAM role.". ListPolicies' IsAttachable field does not identify them (it does
    /// not report False for them), so the policy is selected by path.
    /// </summary>
    private static async Task<string?> FindNonAttachableAwsPolicyArn(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var paginator = iam;

        await foreach (var page in paginator.Paginators.ListPolicies(new ListPoliciesRequest
        {
            Scope = "AWS",
            PathPrefix = "/aws-service-role/",
            MaxItems = 200,
        }).Responses)
        {
            var policies = (page.Policies ?? []);

            if (policies.Count > 0)
            {
                return policies[0].Arn;
            }
        }

        return null;
    }
}
