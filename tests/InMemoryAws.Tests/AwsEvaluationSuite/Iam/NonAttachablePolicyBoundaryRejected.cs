// Translated from behavioral/iam/check_non_attachable_policy_boundary_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.non-attachable-policy-boundary-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NonAttachablePolicyBoundaryRejected
{
    private const string Check = "non-attachable-policy-boundary-rejected";

    private static readonly string TrustPolicyEc2 = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    // A non-attachable AWS-managed policy: it belongs to a service-linked role and is documented
    // ("You cannot attach this policy to your users, groups, or roles.") to be rejected by
    // Put*PermissionsBoundary with PolicyNotAttachable.
    private const string NonAttachablePolicyArn = "arn:aws:iam::aws:policy/aws-service-role/AWSAuditManagerServiceRolePolicy";

    // Positive control: an ordinary attachable AWS-managed policy, used to prove the account and
    // credentials can otherwise set a permissions boundary at all -- without this, a rejection of
    // NON_ATTACHABLE_POLICY_ARN is indistinguishable from "every PutPermissionsBoundary call fails".
    private const string ReadonlyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// PutRolePermissionsBoundary and PutUserPermissionsBoundary with a non-attachable AWS-reserved policy
    /// fail with PolicyNotAttachable and the exact message and set no boundary; ReadOnlyAccess is accepted
    /// and read back as the boundary of both.
    /// </summary>
    [Test]
    [DisplayName("iam.non-attachable-policy-boundary-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicyEc2,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        var (codeRole, messageRole) = await ErrCode(() => iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = NonAttachablePolicyArn,
        }));
        Ensure(codeRole == "PolicyNotAttachable", $"PutRolePermissionsBoundary: expected PolicyNotAttachable, got {codeRole}");
        Ensure(messageRole == "Cannot attach AWS reserved policy to an IAM role.", messageRole);
        var gotRole = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(gotRole.Role.PermissionsBoundary is null, "rejected boundary must not be set on the role");

        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = roleName, PermissionsBoundary = ReadonlyArn });
        ctx.OnCleanup(() => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }));
        var roleWithBoundary = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        var actualRoleBoundary = roleWithBoundary.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualRoleBoundary == ReadonlyArn,
            $"positive control: expected the attachable policy {Py.Repr(ReadonlyArn)} reflected as the role's boundary on an independent GetRole, got {Py.Repr(actualRoleBoundary)}");

        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var (codeUser, messageUser) = await ErrCode(() => iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest
        {
            UserName = userName,
            PermissionsBoundary = NonAttachablePolicyArn,
        }));
        Ensure(codeUser == "PolicyNotAttachable", $"PutUserPermissionsBoundary: expected PolicyNotAttachable, got {codeUser}");
        Ensure(messageUser == "Cannot attach AWS reserved policy to an IAM user.", messageUser);
        var gotUser = await iam.GetUserAsync(new GetUserRequest { UserName = userName });
        Ensure(gotUser.User.PermissionsBoundary is null, "rejected boundary must not be set on the user");

        await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest { UserName = userName, PermissionsBoundary = ReadonlyArn });
        ctx.OnCleanup(() => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName }));
        var userWithBoundary = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        var actualUserBoundary = userWithBoundary.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualUserBoundary == ReadonlyArn,
            $"positive control: expected the attachable policy {Py.Repr(ReadonlyArn)} reflected as the user's boundary on an independent GetUser, got {Py.Repr(actualUserBoundary)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises, because an
    /// over-permissive target accepting what real AWS rejects is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> ErrCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected PolicyNotAttachable, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
