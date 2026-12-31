// Translated from behavioral/iam/check_user_lifecycle_crud.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-lifecycle-crud</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserLifecycleCrud
{
    private const string MsgUpdateMissing = "The user with name {name} cannot be found.";

    /// <summary>
    /// State machine: CreateUser -&gt; active (GetUser/ListUsers reflect it) -&gt; UpdateUser (rename)
    /// -&gt; DeleteUser -&gt; absent (GetUser 404, ListUsers gone, a mutation on the dead id fails).
    /// </summary>
    [Test]
    [DisplayName("iam.user-lifecycle-crud")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var oldName = FidelityContext.UniqueName("sim2real-behav-user-");
        var newName = FidelityContext.UniqueName("sim2real-behav-user-renamed-");
        var currentName = new Dictionary<string, string> { ["name"] = oldName };
        // A path of the check's own scopes ListUsers to this user alone, however many users share
        // the account.
        var path = $"/sim2real/{FidelityContext.UniqueName("lifecycle-")}/";

        async Task Cleanup()
        {
            try
            {
                await iam.DeleteUserAsync(new DeleteUserRequest { UserName = currentName["name"] });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Cleanup);

        var created = await iam.CreateUserAsync(new CreateUserRequest { UserName = oldName, Path = path });
        var userId = created.User.UserId;
        Ensure(created.User.UserName == oldName, $"CreateUser echoed UserName {Py.Repr(created.User.UserName)}, expected {Py.Repr(oldName)}");

        var got = await iam.GetUserAsync(new GetUserRequest { UserName = oldName });
        Ensure(got.User.UserId == userId, $"GetUser returned UserId {Py.Repr(got.User.UserId)}, expected {Py.Repr(userId)}");

        var names = await PollUntil(
            async () => ((await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path })).Users ?? []).Select(u => u.UserName).ToList(),
            ns => ns.Contains(oldName),
            desc: $"{oldName} to appear in ListUsers");
        Ensure(names.Contains(oldName), $"newly created user missing from ListUsers: {Py.Repr(names)}");

        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = oldName, NewUserName = newName });
        currentName["name"] = newName;
        var err = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = oldName }));
        Ensure(err.ErrorCode == "NoSuchEntity", $"expected NoSuchEntity for old name, got {Py.Repr(err)}");
        var expectedMsg = $"The user with name {oldName} cannot be found.";
        Ensure(err.Message == expectedMsg, Py.Repr((err.Message, expectedMsg)));
        var got2 = await iam.GetUserAsync(new GetUserRequest { UserName = newName });
        Ensure(got2.User.UserId == userId, $"GetUser after rename returned UserId {Py.Repr(got2.User.UserId)}, expected {Py.Repr(userId)}");

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = newName });
        var err2 = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = newName }));
        Ensure(err2.ErrorCode == "NoSuchEntity", $"expected NoSuchEntity after delete, got {Py.Repr(err2)}");
        var expectedMsg2 = $"The user with name {newName} cannot be found.";
        Ensure(err2.Message == expectedMsg2, Py.Repr((err2.Message, expectedMsg2)));

        var mutation = await ClientError(() => iam.UpdateUserAsync(new UpdateUserRequest { UserName = newName, NewUserName = oldName }));
        Ensure(mutation.ErrorCode == "NoSuchEntity", $"expected a mutation on the deleted user to fail NoSuchEntity, got {Py.Repr(mutation)}");
        var expectedMutationMsg = MsgUpdateMissing.Replace("{name}", newName, StringComparison.Ordinal);
        Ensure(mutation.Message == expectedMutationMsg, Py.Repr((mutation.Message, expectedMutationMsg)));

        var namesAfter = await PollUntil(
            async () => ((await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path })).Users ?? []).Select(u => u.UserName).ToList(),
            ns => !ns.Contains(newName),
            desc: $"{newName} to disappear from ListUsers");
        Ensure(!namesAfter.Contains(newName), "deleted user still present in ListUsers");
    }

    /// <summary>
    /// Call fn(); return its botocore Error dict. An unexpected SUCCESS raises.
    /// </summary>
    private static async Task<AmazonServiceException> ClientError<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> fn, Func<T, bool> predicate, double timeoutS = 10.0, double intervalS = 0.5, string desc = "")
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            var value = await fn();

            if (predicate(value))
            {
                return value;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"timed out after {timeoutS}s waiting for {desc}; last seen: {Py.Str(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }
}
