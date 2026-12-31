// Translated from behavioral/iam/check_permissions_boundary_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.permissions-boundary-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class PermissionsBoundaryLifecycle
{
    private const string Check = "permissions-boundary-lifecycle";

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

    private static readonly string AllowS3ListPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// Put{Role,User}PermissionsBoundary sets a boundary shown by GetRole/GetUser and
    /// Delete*PermissionsBoundary removes it; a nonexistent boundary ARN fails NoSuchEntity with AWS's
    /// exact message and sets nothing.
    /// </summary>
    [Test]
    [DisplayName("iam.permissions-boundary-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        var policyName = FidelityContext.UniqueName("sim2real-behav-policy-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicyEc2,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = AllowS3ListPolicy,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        var gotRole0 = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(gotRole0.Role.PermissionsBoundary is null, "new role must not have a boundary set");
        var gotUser0 = await iam.GetUserAsync(new GetUserRequest { UserName = userName });
        Ensure(gotUser0.User.PermissionsBoundary is null, "new user must not have a boundary set");

        var fakeArn = policyArn[..^8] + "deadbeef";
        var (code, message) = await ErrCode(() => iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
            PermissionsBoundary = fakeArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a bogus boundary ARN, got {code}");
        var expected = $"Scope ARN: {fakeArn} does not exist or is not attachable.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        var gotRoleUnchanged = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(gotRoleUnchanged.Role.PermissionsBoundary is null, "rejected Put must not set a boundary");

        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = roleName, PermissionsBoundary = policyArn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName }),
            "NoSuchEntity"));
        var gotRole = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        var actualRoleBoundary = gotRole.Role.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualRoleBoundary == policyArn,
            $"expected role boundary {Py.Repr(policyArn)} reflected on an independent GetRole, got {Py.Repr(actualRoleBoundary)}");

        await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest { UserName = userName, PermissionsBoundary = policyArn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName }),
            "NoSuchEntity"));
        var gotUser = await iam.GetUserAsync(new GetUserRequest { UserName = userName });
        var actualUserBoundary = gotUser.User.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualUserBoundary == policyArn,
            $"expected user boundary {Py.Repr(policyArn)} reflected on an independent GetUser, got {Py.Repr(actualUserBoundary)}");

        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName });
        var gotRole2 = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(gotRole2.Role.PermissionsBoundary is null, $"expected boundary gone after delete, got {Py.Repr(gotRole2.Role.PermissionsBoundary)}");

        await iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName });
        var gotUser2 = await iam.GetUserAsync(new GetUserRequest { UserName = userName });
        Ensure(gotUser2.User.PermissionsBoundary is null, $"expected boundary gone after delete, got {Py.Repr(gotUser2.User.PermissionsBoundary)}");
    }

    /// <summary>
    /// Call fn(); return its botocore (error code, error message). An unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> ErrCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected NoSuchEntity, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
