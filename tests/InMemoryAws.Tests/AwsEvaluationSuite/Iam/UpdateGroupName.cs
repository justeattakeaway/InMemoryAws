// Translated from behavioral/iam/check_update_group_name.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-group-name</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateGroupName
{
    /// <summary>
    /// UpdateGroup renames/repaths a group; the new identity is visible via GetGroup with the same
    /// GroupId/CreateDate, and the old name subsequently 404s with NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.update-group-name")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var oldName = FidelityContext.UniqueName("sim2real-behav-group-old-");
        var newName = FidelityContext.UniqueName("sim2real-behav-group-new-");
        var newPath = "/sim2real-updated/";

        var created = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = oldName })).Group;
        var groupId = created.GroupId;
        var createDate = At(created.CreateDate);

        var currentName = new Dictionary<string, string> { ["value"] = oldName };
        ctx.OnCleanup(() => Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = currentName["value"] }), "NoSuchEntity"));

        var before = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = oldName })).Group;
        Ensure(before.Path == "/", $"expected default path '/', got {Py.Repr(before.Path)}");

        await iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = oldName, NewGroupName = newName, NewPath = newPath });
        currentName["value"] = newName;

        var after = await PollGetGroup(iam, newName);
        Ensure(after is not null, "renamed group never became visible under its new name");
        Ensure(after!.GroupName == newName, $"expected GroupName {Py.Repr(newName)}, got {Py.Repr(after!.GroupName)}");
        Ensure(after!.Path == newPath, $"expected Path {Py.Repr(newPath)}, got {Py.Repr(after!.Path)}");
        Ensure(after!.GroupId == groupId, $"GroupId changed across rename: expected {Py.Repr(groupId)}, got {Py.Repr(after!.GroupId)}");
        Ensure(
            At(after!.CreateDate) == createDate,
            $"CreateDate changed across rename: expected {Py.Repr(createDate)}, got {Py.Repr(At(after!.CreateDate))}");
        Ensure(
            after!.Arn.EndsWith($"{newPath}{newName}", StringComparison.Ordinal),
            $"expected Arn to end with {newPath}{Py.Repr(newName)}, got {Py.Repr(after!.Arn)}");

        var (code, message) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = oldName }));
        Ensure(code == "NoSuchEntity", $"old group name should 404 after rename, got {Py.Repr(code)}");
        var expected = $"The group with name {oldName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task<Group?> PollGetGroup(AmazonIdentityManagementServiceClient iam, string groupName, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Group;
            }
            catch (AmazonServiceException e)
            {
                if (e.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        return null;
    }
}
