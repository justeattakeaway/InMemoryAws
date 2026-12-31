// Translated from behavioral/iam/check_group_lifecycle_crud.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.group-lifecycle-crud</summary>
[Category("AwsEvaluationSuite")]
public sealed class GroupLifecycleCrud
{
    /// <summary>
    /// State machine: CreateGroup -&gt; active (GetGroup/ListGroups reflect it) -&gt; UpdateGroup (rename)
    /// -&gt; DeleteGroup -&gt; absent, and a second delete on the dead id fails too.
    /// </summary>
    [Test]
    [DisplayName("iam.group-lifecycle-crud")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var pathPrefix = "/sim2real/";
        var oldName = FidelityContext.UniqueName("sim2real-behav-group-");
        var newName = FidelityContext.UniqueName("sim2real-behav-group-renamed-");
        var created = await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = oldName, Path = pathPrefix });
        var groupId = created.Group.GroupId;
        ctx.OnCleanup(() => Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = newName }), "NoSuchEntity"));

        var got = await iam.GetGroupAsync(new GetGroupRequest { GroupName = oldName });
        Ensure(got.Group.GroupId == groupId, $"GetGroup returned GroupId {Py.Repr(got.Group.GroupId)}, expected {Py.Repr(groupId)}");

        await PollUntil(
            () => GroupNames(iam, pathPrefix),
            names => names!.Contains(oldName),
            description: $"ListGroups reflecting newly created group {Py.Repr(oldName)}");

        await iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = oldName, NewGroupName = newName });
        var (code, message) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = oldName }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for old name, got {code}: {Py.Repr(message)}");
        var expected = $"The group with name {oldName} cannot be found.";
        Ensure(message == expected, $"GetGroup(old name) message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        var got2 = await iam.GetGroupAsync(new GetGroupRequest { GroupName = newName });
        Ensure(got2.Group.GroupId == groupId, $"GetGroup after rename returned GroupId {Py.Repr(got2.Group.GroupId)}, expected {Py.Repr(groupId)}");

        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = newName });
        var (code2, message2) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = newName }));
        Ensure(code2 == "NoSuchEntity", $"expected NoSuchEntity for deleted group, got {code2}: {Py.Repr(message2)}");
        var expected2 = $"The group with name {newName} cannot be found.";
        Ensure(message2 == expected2, $"GetGroup(deleted) message: expected {Py.Repr(expected2)}, got {Py.Repr(message2)}");
        var (code3, message3) = await Error(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = newName }));
        Ensure(code3 == "NoSuchEntity", $"expected a second delete on the dead id to fail too, got {code3}: {Py.Repr(message3)}");
        var expected3 = $"The group with name {newName} cannot be found.";
        Ensure(message3 == expected3, $"DeleteGroup(deleted) message: expected {Py.Repr(expected3)}, got {Py.Repr(message3)}");

        await PollUntil(
            () => GroupNames(iam, pathPrefix),
            names => !names!.Contains(newName),
            description: $"ListGroups no longer showing deleted group {Py.Repr(newName)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// Bounded retry for ListGroups' list-after-write eventual consistency; raises (never returns a stale
    /// value) if the deadline passes without the condition holding.
    /// </summary>
    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 20.0, double intervalS = 1.5, string description = "condition")
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"{description} not observed within {timeoutS}s; last saw {Py.Repr(last)}");
    }

    private static async Task<List<string>?> GroupNames(AmazonIdentityManagementServiceClient iam, string pathPrefix)
    {
        return ((await iam.ListGroupsAsync(new ListGroupsRequest { PathPrefix = pathPrefix })).Groups ?? []).Select(g => g.GroupName).ToList();
    }
}
