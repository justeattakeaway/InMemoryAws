// Translated from behavioral/iam/check_update_group_rename_conflict_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-group-rename-conflict-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateGroupRenameConflictRejected
{
    /// <summary>
    /// UpdateGroup rejects a rename to a NewGroupName that already exists with EntityAlreadyExists and
    /// leaves the source group untouched under its original name; the same call succeeds (positive control)
    /// when the target name is free.
    /// </summary>
    [Test]
    [DisplayName("iam.update-group-rename-conflict-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupA = FidelityContext.UniqueName("sim2real-behav-grename-a-");
        var groupB = FidelityContext.UniqueName("sim2real-behav-grename-b-");

        var createdA = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupA })).Group;
        var createdB = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupB })).Group;

        var currentA = new Dictionary<string, string> { ["value"] = groupA };
        ctx.OnCleanup(() => Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = currentA["value"] }), "NoSuchEntity"));
        ctx.OnCleanup(() => Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupB }), "NoSuchEntity"));

        var (code, message) = await Error(() => iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = groupA, NewGroupName = groupB }));
        Ensure(code == "EntityAlreadyExists", $"expected EntityAlreadyExists, got {Py.Repr(code)}");
        var expected = $"Group with name {groupB} already exists.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Effect absent: group_a is unchanged, group_b is unchanged (not overwritten/merged).
        var unchangedA = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupA })).Group;
        Ensure(
            unchangedA.GroupId == createdA.GroupId,
            $"expected group_a GroupId {Py.Repr(createdA.GroupId)} unchanged, got {Py.Repr(unchangedA.GroupId)}");
        var unchangedB = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupB })).Group;
        Ensure(
            unchangedB.GroupId == createdB.GroupId,
            $"expected group_b GroupId {Py.Repr(createdB.GroupId)} unchanged, got {Py.Repr(unchangedB.GroupId)}");

        // Positive control: renaming to a free name succeeds.
        var freeName = FidelityContext.UniqueName("sim2real-behav-grename-c-");
        await iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = groupA, NewGroupName = freeName });
        currentA["value"] = freeName;
        var renamed = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = freeName })).Group;
        Ensure(renamed.GroupId == createdA.GroupId, $"expected renamed group GroupId {Py.Repr(createdA.GroupId)}, got {Py.Repr(renamed.GroupId)}");
        var (codeOld, messageOld) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = groupA }));
        Ensure(codeOld == "NoSuchEntity", $"expected NoSuchEntity for stale name, got {Py.Repr(codeOld)}");
        var expectedOld = $"The group with name {groupA} cannot be found.";
        Ensure(messageOld == expectedOld, $"expected message {Py.Repr(expectedOld)}, got {Py.Repr(messageOld)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
