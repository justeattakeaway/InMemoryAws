// Translated from behavioral/iam/check_delete_permissions_boundary_nonexistent_404.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-permissions-boundary-nonexistent-404</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletePermissionsBoundaryNonexistent404
{
    /// <summary>
    /// DeleteRolePermissionsBoundary and DeleteUserPermissionsBoundary both return NoSuchEntityException
    /// (404) when no permissions boundary is currently set, and the same call succeeds once a boundary has
    /// actually been attached.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-permissions-boundary-nonexistent-404")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-boundary-role-");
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
        var roleId = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trustPolicy) })).Role.RoleId;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var userName = FidelityContext.UniqueName("sim2real-boundary-user-");
        var userId = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName })).User.UserId;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        // Negative: neither entity has ever had a boundary attached.
        var expectedRole = $"Principal {roleId} does not have scope";
        var expectedUser = $"Principal {userId} does not have scope";
        var (codeRole, messageRole) = await Error(() => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
        }));
        Ensure(codeRole == "NoSuchEntity", $"expected NoSuchEntity for role, got {Py.Repr(codeRole)}");
        Ensure(messageRole == expectedRole, $"expected message {Py.Repr(expectedRole)}, got {Py.Repr(messageRole)}");
        var (codeUser, messageUser) = await Error(() => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest
        {
            UserName = userName,
        }));
        Ensure(codeUser == "NoSuchEntity", $"expected NoSuchEntity for user, got {Py.Repr(codeUser)}");
        Ensure(messageUser == expectedUser, $"expected message {Py.Repr(expectedUser)}, got {Py.Repr(messageUser)}");

        var boundaryArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

        // Positive control: attach a boundary, then delete succeeds and clears it.
        await iam.PutRolePermissionsBoundaryAsync(new PutRolePermissionsBoundaryRequest { RoleName = roleName, PermissionsBoundary = boundaryArn });
        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            role.PermissionsBoundary.PermissionsBoundaryArn == boundaryArn,
            $"expected boundary {Py.Repr(boundaryArn)} on role after Put, got {Py.Repr(role.PermissionsBoundary)}");
        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName });
        var roleAfter = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(roleAfter.PermissionsBoundary is null, $"expected no boundary on role after delete, got {Py.Repr(roleAfter.PermissionsBoundary)}");

        await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest { UserName = userName, PermissionsBoundary = boundaryArn });
        var user = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            user.PermissionsBoundary.PermissionsBoundaryArn == boundaryArn,
            $"expected boundary {Py.Repr(boundaryArn)} on user after Put, got {Py.Repr(user.PermissionsBoundary)}");
        await iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName });
        var userAfter = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(userAfter.PermissionsBoundary is null, $"expected no boundary on user after delete, got {Py.Repr(userAfter.PermissionsBoundary)}");

        // Calling delete again now that it's gone reproduces the same 404, and an
        // independent read confirms the second call did not somehow leave state changed.
        var (codeRoleAgain, messageRoleAgain) = await Error(() => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest
        {
            RoleName = roleName,
        }));
        Ensure(codeRoleAgain == "NoSuchEntity", $"expected NoSuchEntity for role, got {Py.Repr(codeRoleAgain)}");
        Ensure(messageRoleAgain == expectedRole, $"expected message {Py.Repr(expectedRole)}, got {Py.Repr(messageRoleAgain)}");
        var roleFinal = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            roleFinal.PermissionsBoundary is null,
            $"expected no boundary on role after repeated delete, got {Py.Repr(roleFinal.PermissionsBoundary)}");

        var (codeUserAgain, messageUserAgain) = await Error(() => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest
        {
            UserName = userName,
        }));
        Ensure(codeUserAgain == "NoSuchEntity", $"expected NoSuchEntity for user, got {Py.Repr(codeUserAgain)}");
        Ensure(messageUserAgain == expectedUser, $"expected message {Py.Repr(expectedUser)}, got {Py.Repr(messageUserAgain)}");
        var userFinal = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            userFinal.PermissionsBoundary is null,
            $"expected no boundary on user after repeated delete, got {Py.Repr(userFinal.PermissionsBoundary)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
