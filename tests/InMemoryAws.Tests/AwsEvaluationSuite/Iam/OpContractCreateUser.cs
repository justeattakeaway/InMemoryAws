// Translated from behavioral/iam/check_op_contract_create_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-create-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractCreateUser
{
    private const string Check = "op-contract-create-user";

    /// <summary>
    /// CreateUser returns the name, default Path / and a matching Arn; a duplicate fails with
    /// EntityAlreadyExists and its exact message leaving the user, and after delete (exact NoSuchEntity on
    /// GetUser and DeleteUser) the name is reused with a new UserId.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-create-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-user-");
        var created = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        Ensure(created.UserName == userName, $"expected UserName={Py.Repr(userName)}, got {Py.Repr(created.UserName)}");
        Ensure(created.Path == "/", $"expected default Path '/', got {Py.Repr(created.Path)}");
        Ensure(created.Arn.EndsWith($":user/{userName}", StringComparison.Ordinal), $"Arn {Py.Repr(created.Arn)} does not end with :user/{userName}");

        var fetched = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            fetched.UserId == created.UserId,
            $"independent GetUser returned UserId {Py.Repr(fetched.UserId)}, expected {Py.Repr(created.UserId)}");

        var (code, message) = await Error(() => iam.CreateUserAsync(new CreateUserRequest { UserName = userName }));
        Ensure(code == "EntityAlreadyExists", $"expected EntityAlreadyExists, got {code}");
        var expected = $"User with name {userName} already exists.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var unchanged = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            unchanged.UserId == created.UserId,
            $"rejected duplicate CreateUser must not mutate or replace the existing user, but UserId changed from {Py.Repr(created.UserId)} to {Py.Repr(unchanged.UserId)}");

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        var (goneCode, goneMessage) = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = userName }));
        Ensure(goneCode == "NoSuchEntity", $"expected NoSuchEntity for GetUser after delete, got {goneCode}");
        expected = $"The user with name {userName} cannot be found.";
        Ensure(goneMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(goneMessage)}");

        var (redeleteCode, redeleteMessage) = await Error(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        Ensure(redeleteCode == "NoSuchEntity", $"expected NoSuchEntity on double-delete, got {redeleteCode}");
        expected = $"The user with name {userName} cannot be found.";
        Ensure(redeleteMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(redeleteMessage)}");

        var recreated = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = userName,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).User;
        Ensure(recreated.UserName == userName, $"expected recreated UserName={Py.Repr(userName)}, got {Py.Repr(recreated.UserName)}");
        Ensure(recreated.UserId != created.UserId, "a freed UserName must get a fresh UserId, not resurrect the deleted user's identity");
    }

    /// <summary>
    /// Call fn(); return its botocore (code, message). An unexpected SUCCESS raises rather than returning a
    /// falsy sentinel.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected an error, but the call succeeded and returned {Py.Repr(result)}");
}
