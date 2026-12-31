// Translated from behavioral/iam/check_delete_group_with_member_conflict_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-group-with-member-conflict-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteGroupWithMemberConflictRejected
{
    private const string Check = "delete-group-with-member-conflict-rejected";

    /// <summary>
    /// DeleteGroup must be rejected with DeleteConflict while a user is still a member of the group
    /// (distinct trigger from the inline-policy conflict covered elsewhere: here the conflict comes from
    /// group membership, not from any policy).
    /// </summary>
    [Test]
    [DisplayName("iam.delete-group-with-member-conflict-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-behav-membergroup-");
        var userName = FidelityContext.UniqueName("sim2real-behav-memberuser-");

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }), "NoSuchEntity"));

        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = groupName, UserName = userName });
        ctx.OnCleanup(() => Ignore(
            () => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupName, UserName = userName }),
            "NoSuchEntity"));

        var (code, message) = await Error(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));
        Ensure(code == "DeleteConflict", $"expected DeleteConflict deleting a group with a member, got {Py.Repr(code)}");
        var expected = "Cannot delete entity, must remove users from group first.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // the group must still exist, still holding the member, after the rejected delete
        var got = await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName });
        Ensure(
            got.Group.GroupName == groupName,
            $"expected group {Py.Repr(groupName)} to survive the rejected delete, got {Py.Repr(got.Group.GroupName)}");
        HashSet<string> members = (got.Users ?? []).Select(u => u.UserName).ToHashSet();
        Ensure(members.Contains(userName), $"expected {Py.Repr(userName)} still a member of {Py.Repr(groupName)}, got {Py.Repr(members)}");

        // once the conflict is resolved, deletion succeeds normally
        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupName, UserName = userName });
        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName });
        var expectedGone = $"The group with name {groupName} cannot be found.";
        var (codeAfter, messageAfter) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName }));
        Ensure(codeAfter == "NoSuchEntity", $"expected NoSuchEntity reading a deleted group, got {Py.Repr(codeAfter)}");
        Ensure(messageAfter == expectedGone, $"expected message {Py.Repr(expectedGone)}, got {Py.Repr(messageAfter)}");

        // the dead group id is also unusable for a mutation, not just a read
        var (codeMutation, messageMutation) = await Error(() => iam.AddUserToGroupAsync(new AddUserToGroupRequest
        {
            GroupName = groupName,
            UserName = userName,
        }));
        Ensure(codeMutation == "NoSuchEntity", $"expected NoSuchEntity mutating a deleted group, got {Py.Repr(codeMutation)}");
        Ensure(messageMutation == expectedGone, $"expected message {Py.Repr(expectedGone)}, got {Py.Repr(messageMutation)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
