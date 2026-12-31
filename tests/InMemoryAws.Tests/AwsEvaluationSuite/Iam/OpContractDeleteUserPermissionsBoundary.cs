// Translated from behavioral/iam/check_op_contract_delete_user_permissions_boundary.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteUserPermissionsBoundary</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteUserPermissionsBoundary
{
    private const string BoundaryArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// DeleteUserPermissionsBoundary clears a permissions boundary set at creation; the same call against a
    /// nonexistent user is rejected with NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteUserPermissionsBoundary")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, PermissionsBoundary = BoundaryArn });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var before = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        var beforeArn = before.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(beforeArn == BoundaryArn, $"expected boundary {BoundaryArn}, got {beforeArn}");

        // success path
        var resp = await iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName });
        var status = (int)resp.HttpStatusCode;
        Ensure(status == 200, $"expected HTTP 200 from DeleteUserPermissionsBoundary, got {status}");

        var after = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(after.PermissionsBoundary is null, "permissions boundary still present after delete");

        // error boundary: target user does not exist
        var missingUser = FidelityContext.UniqueName("sim2real-nouser-");
        var (code, message) = await Error(() => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest
        {
            UserName = missingUser,
        }));
        // IAM's error Code is the bare name ("NoSuchEntity"), not the botocore exception
        // class name ("NoSuchEntityException").
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for missing user, got {code}");
        var expected = $"User {missingUser} was not found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
