// Translated from behavioral/iam/check_delete_user_in_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-user-in-group</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteUserInGroup
{
    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeleteUser on a user in a group fails with DeleteConflict and the exact message and the user stays;
    /// after removing the membership the same call deletes it (GetUser: exact NoSuchEntity), as it does at
    /// once for a user in no group.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-user-in-group")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // Positive control: deleting a user with no dependents succeeds outright.
        var control = FidelityContext.UniqueName("sim2real-behav-user-control-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = control, Path = "/" });
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = control });
        var (controlCode, controlCodeMsg) = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = control }));
        Ensure(controlCode == ErrNoSuchEntity, $"control user should be gone, got {Py.Repr(controlCode)}");
        Ensure(controlCodeMsg == $"The user with name {control} cannot be found.", $"unexpected error message {Py.Repr(controlCodeMsg)}");

        // Break exactly one thing: add the user to a group.
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var group = FidelityContext.UniqueName("sim2real-behav-grp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = "/" });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { UserName = user, GroupName = group });

        var (code, codeMsg) = await ClientError(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        Ensure(code == ErrDeleteConflict, $"Expected {ErrDeleteConflict}, got {Py.Repr(code)}");
        Ensure(codeMsg == "Cannot delete entity, must remove users from group first.", $"unexpected error message {Py.Repr(codeMsg)}");

        // Effect absent: an independent read shows the user is still there.
        var stillThere = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.UserName;
        Ensure(stillThere == user, $"user should still exist after DeleteConflict, got {Py.Repr(stillThere)}");

        // Restore: remove the membership, then the identical call succeeds.
        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { UserName = user, GroupName = group });
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
        var (goneCode, goneCodeMsg) = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = user }));
        Ensure(goneCode == ErrNoSuchEntity, $"user should be gone once ungrouped, got {Py.Repr(goneCode)}");
        Ensure(goneCodeMsg == $"The user with name {user} cannot be found.", $"unexpected error message {Py.Repr(goneCodeMsg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
