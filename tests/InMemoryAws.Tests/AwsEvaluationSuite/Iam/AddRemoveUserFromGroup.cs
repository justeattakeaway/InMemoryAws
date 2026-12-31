// Translated from behavioral/iam/check_add_remove_user_from_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.add-remove-user-from-group</summary>
[Category("AwsEvaluationSuite")]
public sealed class AddRemoveUserFromGroup
{
    /// <summary>
    /// AddUserToGroup -&gt; ListGroupsForUser shows membership; RemoveUserFromGroup removes it.
    /// </summary>
    [Test]
    [DisplayName("iam.add-remove-user-from-group")]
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
        var resp = await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = user });
        List<string> groupNames = (resp.Groups ?? []).Select(g => g.GroupName).ToList();
        Ensure(groupNames.Contains(group), $"expected {group} in ListGroupsForUser after AddUserToGroup, got {Py.Repr(groupNames)}");
        // Remove
        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { UserName = user, GroupName = group });
        resp = await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = user });
        groupNames = (resp.Groups ?? []).Select(g => g.GroupName).ToList();
        Ensure(!groupNames.Contains(group), $"expected {group} absent from ListGroupsForUser after RemoveUserFromGroup, got {Py.Repr(groupNames)}");
    }
}
