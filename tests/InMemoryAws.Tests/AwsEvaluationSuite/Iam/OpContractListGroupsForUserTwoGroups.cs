// Translated from behavioral/iam/check_op_contract_list_groups_for_user_two_groups.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listGroupsForUser-two-groups</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListGroupsForUserTwoGroups
{
    /// <summary>
    /// ListGroupsForUser lists exactly the user's two groups, reflects a removal, and rejects a missing
    /// user with NoSuchEntity and the exact message. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListGroupsForUser.html
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listGroupsForUser-two-groups")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-batch09-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var groupA = FidelityContext.UniqueName("sim2real-batch09-grp-a-");
        var groupB = FidelityContext.UniqueName("sim2real-batch09-grp-b-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupA });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupA }));
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupB });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupB }));

        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = groupA, UserName = userName });
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = groupB, UserName = userName });
        ctx.OnCleanup(() => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupB, UserName = userName }));

        var resp = await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = userName });
        HashSet<string> names = (resp.Groups ?? []).Select(g => g.GroupName).ToHashSet();
        Ensure(names.SetEquals([groupA, groupB]), $"expected exactly {{group_a, group_b}}, got {Py.Repr(names)}");

        await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupA, UserName = userName });
        var respAfterRemoval = await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = userName });
        var namesAfterRemoval = (respAfterRemoval.Groups ?? []).Select(g => g.GroupName).ToHashSet();
        Ensure(
            namesAfterRemoval.SetEquals([groupB]),
            $"expected exactly {{group_b}} after removing {userName} from {groupA}, got {Py.Repr(namesAfterRemoval)}");

        var bogusUser = FidelityContext.UniqueName("sim2real-batch09-missing-user-");
        var (code, message) = await Error(() => iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = bogusUser }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The user with name {bogusUser} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
