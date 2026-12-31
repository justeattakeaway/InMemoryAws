// Translated from behavioral/iam/check_get_nonexistent_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-nonexistent-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetNonexistentUser
{
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// GetUser on a never-created name fails with NoSuchEntity and its exact message, while a created user
    /// is returned; after that user is deleted, GetUser and DeleteUser on it fail the same way.
    /// </summary>
    [Test]
    [DisplayName("iam.get-nonexistent-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var realName = FidelityContext.UniqueName("sim2real-behav-realuser-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = realName });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = realName }), "NoSuchEntity"));

        var resp = await iam.GetUserAsync(new GetUserRequest { UserName = realName });
        Ensure(
            resp.User.UserName == realName,
            $"positive control: expected GetUser({realName}) to return that UserName, got {Py.Repr(resp.User.UserName)}");

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = realName });

        var expected = $"The user with name {realName} cannot be found.";
        var (codeDeleted, message) = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = realName }));
        Ensure(codeDeleted == ErrNoSuchEntity, $"GetUser on deleted user: expected {ErrNoSuchEntity}, got {codeDeleted}");
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        (var codeDeletedMutation, message) = await Error(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = realName }));
        Ensure(codeDeletedMutation == ErrNoSuchEntity, $"DeleteUser on already-deleted user: expected {ErrNoSuchEntity}, got {codeDeletedMutation}");
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var ghostName = FidelityContext.UniqueName("sim2real-behav-ghost-user-");
        (var codeNeverExisted, message) = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = ghostName }));
        Ensure(codeNeverExisted == ErrNoSuchEntity, $"GetUser on a name that was never created: expected {ErrNoSuchEntity}, got {codeNeverExisted}");
        expected = $"The user with name {ghostName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it raises. Raises if fn() succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");
}
