// Translated from behavioral/iam/check_permissions_boundary_non_attachable_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.permissions-boundary-non-attachable-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PermissionsBoundaryNonAttachablePolicyRejected
{
    private const string Check = "permissions-boundary-non-attachable-policy-rejected";

    private static readonly string TrustDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });
    private const string ValidBoundaryArn = "arn:aws:iam::aws:policy/AmazonS3ReadOnlyAccess";

    /// <summary>
    /// PutRolePermissionsBoundary rejects a non-attachable AWS managed policy (e.g. one scoped to a
    /// service-linked role) with PolicyNotAttachable and leaves the role without a boundary; the same call
    /// with an ordinary attachable managed policy succeeds (positive control).
    /// </summary>
    [Test]
    [DisplayName("iam.permissions-boundary-non-attachable-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var nonAttachableArn = await FindNonAttachableAwsPolicy(iam);

        if (nonAttachableArn is null)
        {
            throw Fail("no non-attachable AWS managed policy discoverable in this partition");
        }

        var roleName = FidelityContext.UniqueName("sim2real-behav-rboundary-neg-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustDoc,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        var (code, message) = await ErrorCode(() => iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = nonAttachableArn,
        }));
        Ensure(code == "PolicyNotAttachable", $"expected PolicyNotAttachable, got {Py.Repr(code)}");
        Ensure(message == "Cannot attach AWS reserved policy to an IAM role.", message);

        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(role.PermissionsBoundary is null, "rejected boundary must not have been applied");

        // Positive control: an attachable managed policy is accepted as a boundary on the same role.
        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = ValidBoundaryArn,
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }),
            "NoSuchEntity"));
        var roleAfter = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        var actualBoundaryArn = roleAfter.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualBoundaryArn == ValidBoundaryArn,
            $"expected the attachable positive-control policy {Py.Repr(ValidBoundaryArn)} reflected as the role's boundary on an independent GetRole, got {Py.Repr(actualBoundaryArn)}");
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
    /// "/aws-service-role/" path. ListPolicies' own IsAttachable field no longer reports False for any
    /// AWS-managed policy in this partition, so filtering on it always comes up empty; the path reservation
    /// is the durable signal — PutRolePermissionsBoundary still rejects every policy found there
    /// identically with PolicyNotAttachable.
    /// </summary>
    private static async Task<string?> FindNonAttachableAwsPolicy(AmazonIdentityManagementServiceClient iam)
    {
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
