// Translated from behavioral/iam/check_update_user_rename_carries_access_keys_and_group_membership.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-user-rename-carries-access-keys-and-group-membership</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateUserRenameCarriesAccessKeysAndGroupMembership
{
    /// <summary>
    /// UpdateUser renames the same principal: its access key and group membership carry over to the new
    /// name without re-issue or re-add, and the old name fails with NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.update-user-rename-carries-access-keys-and-group-membership")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var oldName = FidelityContext.UniqueName("sim2real-behav-usr-old-");
        var newName = FidelityContext.UniqueName("sim2real-behav-usr-new-");
        var groupName = FidelityContext.UniqueName("sim2real-behav-grp-");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = oldName, Tags = [new Tag { Key = "sim2real:managed", Value = "true" }] });
        var activeName = new Dictionary<string, string> { ["name"] = oldName };

        async Task CleanupUser()
        {
            try
            {
                await iam.DeleteUserAsync(new DeleteUserRequest { UserName = activeName["name"] });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(CleanupUser);

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        var accessKeyId = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = oldName })).AccessKey.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = activeName["name"], AccessKeyId = accessKeyId }));

        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = groupName, UserName = oldName });
        ctx.OnCleanup(() => Ignore(
            () => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupName, UserName = activeName["name"] }),
            "NoSuchEntity"));

        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = oldName, NewUserName = newName });
        // cleanup must now target the renamed user
        activeName["name"] = newName;

        var renamedUser = await PollUntil(() => GetUserOrNone(iam, newName), u => u is not null, timeoutS: 20.0);
        Ensure(renamedUser!.UserName == newName, $"expected UserName {Py.Repr(newName)} after rename, got {Py.Repr(renamedUser!.UserName)}");

        // --- The access key followed the rename: same key id, now reporting the new owner.
        var keysUnderNew = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = newName })).AccessKeyMetadata ?? []);
        Ensure(
            (keysUnderNew.Select(k => k.AccessKeyId).ToList()).SequenceEqual([accessKeyId]),
            $"expected exactly the pre-rename access key {Py.Repr(accessKeyId)} under the new name, got {Py.Repr(keysUnderNew.Select(k => k.AccessKeyId).ToList())}");
        Ensure(
            keysUnderNew[0].UserName == newName,
            $"expected the access key's UserName to report the renamed principal {Py.Repr(newName)}, got {Py.Repr(keysUnderNew[0].UserName)}");
        var (oldNameKeysCode, oldNameKeysMsg) = await Error(() => iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = oldName }));
        Ensure(
            oldNameKeysCode == "NoSuchEntity",
            $"expected ListAccessKeys(UserName={Py.Repr(oldName)}) to 404 with NoSuchEntity after rename, got {Py.Repr(oldNameKeysCode)}");
        var expected = $"The user with name {oldName} cannot be found.";
        Ensure(oldNameKeysMsg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(oldNameKeysMsg)}");

        // --- The group membership followed the rename too: GetGroup lists only the new name.
        var groupMembers = ((await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Users ?? []).Select(u => u.UserName).ToList();
        Ensure(
            groupMembers.SequenceEqual([newName]),
            $"expected GetGroup({Py.Repr(groupName)}) to list exactly the renamed user {Py.Repr(newName)}, got {Py.Repr(groupMembers)}");
        var groupsForNew = ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = newName })).Groups ?? []).Select(g => g.GroupName).ToList();
        Ensure(
            groupsForNew.Contains(groupName),
            $"expected ListGroupsForUser({Py.Repr(newName)}) to include {Py.Repr(groupName)}, got {Py.Repr(groupsForNew)}");
        var (oldNameGroupsCode, oldNameGroupsMsg) = await Error(() => iam.ListGroupsForUserAsync(new ListGroupsForUserRequest
        {
            UserName = oldName,
        }));
        Ensure(
            oldNameGroupsCode == "NoSuchEntity",
            $"expected ListGroupsForUser(UserName={Py.Repr(oldName)}) to 404 with NoSuchEntity after rename, got {Py.Repr(oldNameGroupsCode)}");
        expected = $"The user with name {oldName} cannot be found.";
        Ensure(oldNameGroupsMsg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(oldNameGroupsMsg)}");
    }

    private static async Task<User?> GetUserOrNone(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            return (await iam.GetUserAsync(new GetUserRequest { UserName = name })).User;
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

        if (!predicate(result))
        {
            throw Fail($"condition not observed within {timeoutS}s; last saw {Py.Repr(result)}");
        }

        return result;
    }

    /// <summary>
    /// (code, message) of the ClientError fn() raises; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
