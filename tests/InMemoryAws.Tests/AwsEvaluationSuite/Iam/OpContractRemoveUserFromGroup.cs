// Translated from behavioral/iam/check_op_contract_remove_user_from_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-remove-user-from-group</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractRemoveUserFromGroup
{
    private const string Check = "op-contract-remove-user-from-group";

    /// <summary>
    /// RemoveUserFromGroup detaches membership; removing a user that never existed is rejected.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-remove-user-from-group")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-group-");
        var userName = FidelityContext.UniqueName("sim2real-user-");

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = groupName, UserName = userName });
        var before = await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName });
        List<string> beforeNames = (before.Users ?? []).Select(u => u.UserName).ToList();
        Ensure(beforeNames.SequenceEqual([userName]), $"expected only {Py.Repr(userName)} in the group, got {Py.Repr(beforeNames)}");

        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupName, UserName = userName });
        var after = await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName });
        Ensure(Py.Equal((after.Users ?? []), Array.Empty<object>()), $"expected no members left in the group, got {Py.Repr((after.Users ?? []))}");

        // Removing an already-detached user from a group that still exists is a no-op, not an
        // error, as long as the user and group both still exist.
        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupName, UserName = userName });
        var idempotent = await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName });
        Ensure(
            Py.Equal((idempotent.Users ?? []), Array.Empty<object>()),
            $"expected the already-detached user's second removal to stay a no-op, got {Py.Repr((idempotent.Users ?? []))}");

        // Error boundary: a genuine NoSuchEntity boundary requires an entity that does not exist
        // at all, e.g. a user name that was never created.
        var missingUserName = FidelityContext.UniqueName("sim2real-missing-user-");
        var (code, message) = await ErrorCode(() => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest
        {
            GroupName = groupName,
            UserName = missingUserName,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The user with name {missingUserName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its (error code, error message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected NoSuchEntity, but the call succeeded and returned {Py.Repr(result)}");
}
