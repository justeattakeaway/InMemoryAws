// Translated from behavioral/iam/check_put_user_permissions_boundary_non_attachable_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-user-permissions-boundary-non-attachable-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutUserPermissionsBoundaryNonAttachableRejected
{
    private const string ReadonlyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// PutUserPermissionsBoundary rejects the same class of non-attachable AWS managed policy ARNs with
    /// PolicyNotAttachableException, leaves the user unmodified, while an attachable policy ARN (positive
    /// control) succeeds and is reflected on GetUser.
    /// </summary>
    [Test]
    [DisplayName("iam.put-user-permissions-boundary-non-attachable-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = userName,
            Tags = [new Tag { Key = "sim2real", Value = "put-user-permissions-boundary-non-attachable-rejected" }],
        });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var nonAttachableArn = await FindNonAttachableAwsPolicyArn(ctx);

        if (nonAttachableArn is null)
        {
            throw Fail("no non-attachable AWS managed policy discoverable in this partition");
        }

        var userBefore = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            userBefore.PermissionsBoundary is null,
            $"expected no PermissionsBoundary on a fresh user, got {Py.Repr(userBefore.PermissionsBoundary)}");

        var (code, message) = await ErrorCode(() => iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest
        {
            UserName = userName,
            PermissionsBoundary = nonAttachableArn,
        }));
        Ensure(code == "PolicyNotAttachable", $"expected PolicyNotAttachable, got {Py.Repr(code)}");
        Ensure(message == "Cannot attach AWS reserved policy to an IAM user.", message);

        var userAfterReject = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            userAfterReject.PermissionsBoundary is null,
            $"rejected PutUserPermissionsBoundary must not set a boundary, got {Py.Repr(userAfterReject.PermissionsBoundary)}");

        // Positive control: an attachable AWS managed policy is accepted as a boundary.
        await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest { UserName = userName, PermissionsBoundary = ReadonlyArn });
        ctx.OnCleanup(() => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName }));
        var userWithBoundary = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        var actualBoundaryArn = userWithBoundary.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualBoundaryArn == ReadonlyArn,
            $"expected the attachable positive-control policy {Py.Repr(ReadonlyArn)} reflected as the user's boundary on an independent GetUser, got {Py.Repr(actualBoundaryArn)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises, because an
    /// over-permissive target accepting what real AWS rejects is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected PolicyNotAttachable, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// Locate an AWS-managed policy that PutUserPermissionsBoundary rejects with PolicyNotAttachable: the
    /// internal policies reserved for service-linked roles, which live exclusively under the reserved
    /// "/aws-service-role/" path. Does NOT filter on IsAttachable: ListPolicies' IsAttachable field does
    /// not reliably report False for these policies, so a filter on that field can come up empty. The path
    /// reservation is the durable signal — every policy under /aws-service-role/ is rejected by
    /// Put*PermissionsBoundary with PolicyNotAttachable regardless of what IsAttachable reports.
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
