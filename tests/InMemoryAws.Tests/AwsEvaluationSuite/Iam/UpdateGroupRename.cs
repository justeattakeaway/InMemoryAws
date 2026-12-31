// Translated from behavioral/iam/check_update_group_rename.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-group-rename</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateGroupRename
{
    /// <summary>
    /// UpdateGroup renaming/re-pathing a group updates its ARN, keeps its GroupId stable, and the group
    /// remains retrievable only under its new identity.
    /// </summary>
    [Test]
    [DisplayName("iam.update-group-rename")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var oldName = FidelityContext.UniqueName("sim2real-behav-grp-old-");
        var newName = FidelityContext.UniqueName("sim2real-behav-grp-new-");
        var oldPath = "/";
        var newPath = "/sim2real-renamed/";

        var created = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = oldName, Path = oldPath })).Group;

        var activeName = new Dictionary<string, string> { ["name"] = oldName };

        async Task Cleanup()
        {
            try
            {
                await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = activeName["name"] });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Cleanup);

        var oldArn = created.Arn;
        Ensure(oldArn.EndsWith($":group{oldPath}{oldName}", StringComparison.Ordinal), oldArn);

        await iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = oldName, NewGroupName = newName, NewPath = newPath });
        // cleanup must now target the renamed group
        activeName["name"] = newName;

        var group = await PollUntil(() => GetGroupOrNone(iam, newName), g => g is not null, timeoutS: 20.0);
        Ensure(group is not null, "renamed group never became retrievable under new name");
        Ensure(group!.GroupName == newName, $"expected GroupName {Py.Repr(newName)}, got {Py.Repr(group!.GroupName)}");
        Ensure(group!.Path == newPath, $"expected Path {Py.Repr(newPath)}, got {Py.Repr(group!.Path)}");
        Ensure(group!.GroupId == created.GroupId, "GroupId must stay stable across rename");
        Ensure(group!.Arn != oldArn, $"Arn must change after rename, still {Py.Repr(oldArn)}");
        Ensure(group!.Arn.EndsWith($":group{newPath}{newName}", StringComparison.Ordinal), group!.Arn);

        // old identity must be gone: an independent read 404s, and a mutation on the dead id also fails
        var (oldReadCode, oldReadMessage) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = oldName }));
        Ensure(oldReadCode == "NoSuchEntity", $"expected NoSuchEntity reading old name, got {Py.Repr(oldReadCode)}");
        var expectedRead = $"The group with name {oldName} cannot be found.";
        Ensure(oldReadMessage == expectedRead, $"expected message {Py.Repr(expectedRead)}, got {Py.Repr(oldReadMessage)}");

        var (oldMutateCode, oldMutateMessage) = await Error(() => iam.UpdateGroupAsync(new UpdateGroupRequest
        {
            GroupName = oldName,
            NewGroupName = oldName,
        }));
        Ensure(oldMutateCode == "NoSuchEntity", $"expected NoSuchEntity mutating dead old name, got {Py.Repr(oldMutateCode)}");
        var expectedMutate = $"The group with name {oldName} cannot be found.";
        Ensure(oldMutateMessage == expectedMutate, $"expected message {Py.Repr(expectedMutate)}, got {Py.Repr(oldMutateMessage)}");
    }

    private static async Task<Group?> GetGroupOrNone(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            return (await iam.GetGroupAsync(new GetGroupRequest { GroupName = name })).Group;
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "NoSuchEntity")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 20.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var result = await probe();

        while (!predicate(result) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            result = await probe();
        }

        return result;
    }

    /// <summary>
    /// Call fn(); return the botocore (Code, Message) of the ClientError it raises. An unexpected SUCCESS
    /// raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
