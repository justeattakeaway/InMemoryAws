// Translated from behavioral/iam/check_update_group_name_conflict_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-group-name-conflict-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateGroupNameConflictRejected
{
    /// <summary>
    /// UpdateGroup to a name already taken by another group is rejected and neither group is mutated.
    /// </summary>
    [Test]
    [DisplayName("iam.update-group-name-conflict-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var groupA = FidelityContext.UniqueName("sim2real-behav-groupa-");
        var groupB = FidelityContext.UniqueName("sim2real-behav-groupb-");
        var freshName = FidelityContext.UniqueName("sim2real-behav-groupa2-");

        var groupAId = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupA })).Group.GroupId;
        ctx.OnCleanup(() => SafeDeleteGroup(iam, groupA));
        ctx.OnCleanup(() => SafeDeleteGroup(iam, freshName));
        var groupBId = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupB })).Group.GroupId;
        ctx.OnCleanup(() => SafeDeleteGroup(iam, groupB));

        var (code, message) = await Error(() => iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = groupA, NewGroupName = groupB }));
        Ensure(code == "EntityAlreadyExists", $"expected EntityAlreadyExists, got {code}");
        var expected = $"Group with name {groupB} already exists.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Neither group's identity was disturbed by the rejected rename.
        var aAfter = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupA })).Group;
        var bAfter = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupB })).Group;
        Ensure(aAfter.GroupId == groupAId, "a_after['GroupId'] == group_a_id");
        Ensure(bAfter.GroupId == groupBId, "b_after['GroupId'] == group_b_id");

        // Positive control: renaming group A to a genuinely free name succeeds.
        await iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = groupA, NewGroupName = freshName });

        var renamed = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = freshName })).Group;
        Ensure(renamed.GroupId == groupAId, "renamed['GroupId'] == group_a_id");
        var (staleCode, staleMessage) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = groupA }));
        Ensure(staleCode == "NoSuchEntity", $"expected NoSuchEntity for the stale name, got {staleCode}");
        var expectedStale = $"The group with name {groupA} cannot be found.";
        Ensure(staleMessage == expectedStale, $"expected message {Py.Repr(expectedStale)}, got {Py.Repr(staleMessage)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected rejection, but call succeeded and returned {Py.Repr(result)}");

    private static async Task SafeDeleteGroup(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name });
        }
        catch (AmazonServiceException err)
        {
            if (err.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
