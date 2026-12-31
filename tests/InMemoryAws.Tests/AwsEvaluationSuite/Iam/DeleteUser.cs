// Translated from behavioral/iam/check_delete_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteUser
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string MovedPath = "/renamed/";

    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeleteUser removes the user: GetUser returns NoSuchEntity, a further mutation on the dead name also
    /// fails NoSuchEntity, and the freed username is reusable by a fresh CreateUser.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });

        var (code, codeMsg) = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = name }));
        Ensure(code == ErrNoSuchEntity, $"expected NoSuchEntity after delete, got {code}");
        Ensure(codeMsg == $"The user with name {name} cannot be found.", $"unexpected error message {Py.Repr(codeMsg)}");

        var (mutateCode, mutateCodeMsg) = await ClientError(() => iam.UpdateUserAsync(new UpdateUserRequest
        {
            UserName = name,
            NewPath = MovedPath,
        }));
        Ensure(mutateCode == ErrNoSuchEntity, $"mutation on a deleted user should still be NoSuchEntity, got {mutateCode}");
        Ensure(mutateCodeMsg == $"The user with name {name} cannot be found.", $"unexpected error message {Py.Repr(mutateCodeMsg)}");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = "/" });
        var recreated = await iam.GetUserAsync(new GetUserRequest { UserName = name });
        Ensure(recreated.User.UserName == name, "freed username should be reusable by a fresh CreateUser");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
