// Translated from behavioral/iam/check_delete_group_with_members.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-group-with-members</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteGroupWithMembers
{
    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeleteGroup on an empty group succeeds outright. The identical call on a group that still has a
    /// member fails DeleteConflict and the group survives; once the member is removed, the SAME delete call
    /// succeeds and the group is gone and unusable.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-group-with-members")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // Positive control: an empty group deletes cleanly.
        var controlGroup = FidelityContext.UniqueName("sim2real-behav-grp-control-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = controlGroup });
        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = controlGroup });
        var (controlCode, controlMessage) = await ErrorCode(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = controlGroup }));
        Ensure(controlCode == ErrNoSuchEntity, $"control group should be gone, got {Py.Repr(controlCode)}");
        Ensure(
            controlMessage == $"The group with name {controlGroup} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(controlMessage)}");

        // Break exactly one thing: give the group under test a member.
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var group = FidelityContext.UniqueName("sim2real-behav-grp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = "/" });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { UserName = user, GroupName = group });
        ctx.OnCleanup(() => Ignore(
            () => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { UserName = user, GroupName = group }),
            "NoSuchEntity"));

        var (conflictCode, conflictMessage) = await ErrorCode(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }));
        Ensure(conflictCode == ErrDeleteConflict, $"Expected {ErrDeleteConflict}, got {Py.Repr(conflictCode)}");
        Ensure(
            conflictMessage == "Cannot delete entity, must remove users from group first.",
            $"expected the exact DeleteConflict message AWS returns, got {Py.Repr(conflictMessage)}");

        // Effect absent: the rejected delete left the group in place.
        var survived = await iam.GetGroupAsync(new GetGroupRequest { GroupName = group });
        Ensure(survived.Group.GroupName == group, "group should still exist after DeleteConflict");

        // Restore, then the identical call succeeds.
        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { UserName = user, GroupName = group });
        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group });

        // Gone and unusable: an independent read 404s, and a mutation on the dead id also fails.
        var (goneCode, goneMessage) = await ErrorCode(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = group }));
        Ensure(goneCode == ErrNoSuchEntity, $"group should be gone, got {Py.Repr(goneCode)}");
        Ensure(
            goneMessage == $"The group with name {group} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(goneMessage)}");
        var (mutateCode, mutateMessage) = await ErrorCode(() => iam.AddUserToGroupAsync(new AddUserToGroupRequest
        {
            UserName = user,
            GroupName = group,
        }));
        Ensure(mutateCode == ErrNoSuchEntity, $"add-to-dead-group should 404, got {Py.Repr(mutateCode)}");
        Ensure(
            mutateMessage == $"The group with name {group} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(mutateMessage)}");
    }

    private static Task<(string Code, string Message)> ErrorCode(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected a ClientError, call succeeded");
}
