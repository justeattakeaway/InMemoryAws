// Translated from behavioral/iam/check_list_groups_entry_agrees_with_get_group_across_rename_and_move.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-groups-entry-agrees-with-get-group-across-rename-and-move</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListGroupsEntryAgreesWithGetGroupAcrossRenameAndMove
{
    private static readonly (string, string, string, string, string) Fields = ("Arn", "CreateDate", "GroupId", "GroupName", "Path");

    /// <summary>
    /// A group's ListGroups entry carries the same Arn, CreateDate, GroupId, GroupName and Path as
    /// GetGroup, and both follow an UpdateGroup rename and path move with GroupId and CreateDate kept.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListGroups.html
    /// </summary>
    [Test]
    [DisplayName("iam.list-groups-entry-agrees-with-get-group-across-rename-and-move")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var root = "/" + FidelityContext.UniqueName("sim2real-grp-tree-") + "/";
        var oldPath = root + "first/";
        var newPath = root + "second/";
        var oldName = FidelityContext.UniqueName("sim2real-grp-a-");
        var newName = FidelityContext.UniqueName("sim2real-grp-b-");

        var created = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = oldName, Path = oldPath })).Group;
        ctx.OnCleanup(DropGroup(iam, oldName));

        var listed = (await WaitListed(iam, oldPath, oldName, present: true))[oldName];
        var got = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = oldName })).Group;

        foreach (var field in new[] { Fields.Item1, Fields.Item2, Fields.Item3, Fields.Item4, Fields.Item5 })
        {
            Ensure(
                Py.Equal(Member(listed!, field), Member(got, field)),
                $"{field}: ListGroups has {Py.Repr(Member(listed!, field))}, GetGroup has {Py.Repr(Member(got, field))}");
        }

        var wantArn = $"arn:aws:iam::{ctx.Account}:group{oldPath}{oldName}";
        Ensure(got.Arn == wantArn, $"GetGroup Arn {Py.Repr(got.Arn)}, expected {Py.Repr(wantArn)}");
        Ensure(got.Path == oldPath, $"GetGroup Path {Py.Repr(got.Path)}, expected {Py.Repr(oldPath)}");
        Ensure(got.GroupId == created.GroupId, $"GetGroup GroupId {Py.Repr(got.GroupId)} differs from CreateGroup's {Py.Repr(created.GroupId)}");

        await iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = oldName, NewGroupName = newName, NewPath = newPath });
        ctx.OnCleanup(DropGroup(iam, newName));

        var moved = (await WaitListed(iam, newPath, newName, present: true))[newName];
        var after = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = newName })).Group;

        foreach (var field in new[] { Fields.Item1, Fields.Item2, Fields.Item3, Fields.Item4, Fields.Item5 })
        {
            Ensure(
                Py.Equal(Member(moved!, field), Member(after, field)),
                $"after the move, {field}: ListGroups has {Py.Repr(Member(moved!, field))}, GetGroup has {Py.Repr(Member(after, field))}");
        }

        var wantNewArn = $"arn:aws:iam::{ctx.Account}:group{newPath}{newName}";
        Ensure(after.Arn == wantNewArn, $"moved Arn {Py.Repr(after.Arn)}, expected {Py.Repr(wantNewArn)}");
        Ensure(after.Path == newPath, $"moved Path {Py.Repr(after.Path)}, expected {Py.Repr(newPath)}");
        Ensure(after.GroupId == got.GroupId, $"GroupId changed across the rename: {Py.Repr(got.GroupId)} -> {Py.Repr(after.GroupId)}");
        Ensure(
            At(after.CreateDate) == At(got.CreateDate),
            $"CreateDate changed across the rename: {Py.Repr(At(got.CreateDate))} -> {Py.Repr(At(after.CreateDate))}");

        var leftBehind = await WaitListed(iam, oldPath, oldName, present: false);
        Ensure(
            !leftBehind.ContainsKey(newName),
            $"the moved group still lists under its old path: {Py.Repr(leftBehind.Keys.Order(StringComparer.Ordinal).ToList())}");
        var (code, message) = await Refusal(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = oldName }));
        Ensure(
            (code, message) == ("NoSuchEntity", $"The group with name {oldName} cannot be found."),
            $"GetGroup by the name given up in the rename answered {Py.Repr(code)}: {Py.Repr(message)}");
    }

    /// <summary>
    /// Delete group `name`; a group already gone (renamed away or deleted) is fine.
    /// </summary>
    private static Func<Task> DropGroup(AmazonIdentityManagementServiceClient iam, string name)
    {
        async Task Undo()
        {
            try
            {
                await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        return Undo;
    }

    /// <summary>
    /// Every group ListGroups returns under `prefix`, keyed by name, across all pages.
    /// </summary>
    private static async Task<Dictionary<string, object?>> Listed(AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var found = new Dictionary<string, object?>();

        await foreach (var page in iam.Paginators.ListGroups(new ListGroupsRequest { PathPrefix = prefix }).Responses)
        {
            foreach (var entry in (page.Groups ?? []))
            {
                found[entry.GroupName] = entry;
            }
        }

        return found;
    }

    /// <summary>
    /// Poll ListGroups under `prefix` until `want` is (or is no longer) listed.
    /// </summary>
    private static async Task<Dictionary<string, object?>> WaitListed(AmazonIdentityManagementServiceClient iam, string prefix, string want, bool present, double budgetS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var found = await Listed(iam, prefix);

            if ((found.ContainsKey(want)) == present)
            {
                return found;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"after {budgetS}s ListGroups under the path prefix still {(present ? "lacks" : "holds")} the group; listed {Py.Repr(found.Keys.Order(StringComparer.Ordinal).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// `(code, message)` of the error `call` raises; a call that succeeds raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the call was expected to be refused but returned {Py.Repr(answer)}");
}
