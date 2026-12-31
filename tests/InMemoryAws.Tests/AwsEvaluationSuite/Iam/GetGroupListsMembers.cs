// Translated from behavioral/iam/check_get_group_lists_members.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-group-lists-members</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetGroupListsMembers
{
    /// <summary>
    /// GetGroup returns exactly the added member, and no longer lists it after removal.
    /// </summary>
    [Test]
    [DisplayName("iam.get-group-lists-members")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var group = FidelityContext.UniqueName("sim2real-behav-grp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }));
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { UserName = user, GroupName = group });
        ctx.OnCleanup(() => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { UserName = user, GroupName = group }));
        var resp = await iam.GetGroupAsync(new GetGroupRequest { GroupName = group });
        List<string> userNames = (resp.Users ?? []).Select(u => u.UserName).ToList();
        Ensure(userNames.SequenceEqual([user]), $"expected only {Py.Repr(user)} in group {Py.Repr(group)}, got {Py.Repr(userNames)}");

        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { UserName = user, GroupName = group });
        resp = await iam.GetGroupAsync(new GetGroupRequest { GroupName = group });
        userNames = (resp.Users ?? []).Select(u => u.UserName).ToList();
        Ensure(!userNames.Contains(user), $"expected {Py.Repr(user)} removed from group {Py.Repr(group)}, still present in {Py.Repr(userNames)}");
    }
}
