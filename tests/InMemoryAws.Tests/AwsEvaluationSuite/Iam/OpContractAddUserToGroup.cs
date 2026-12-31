// Translated from behavioral/iam/check_op_contract_add_user_to_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-add-user-to-group</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractAddUserToGroup
{
    /// <summary>
    /// AddUserToGroup: success-path membership is observable via ListGroupsForUser; error boundary is
    /// NoSuchEntityException for a GroupName that doesn't exist.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-add-user-to-group")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-user-");
        await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = userName,
            Tags = [new Tag { Key = "sim2real", Value = "op-contract-add-user-to-group" }],
        });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var groupName = FidelityContext.UniqueName("sim2real-group-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = groupName, UserName = userName });
        ctx.OnCleanup(() => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupName, UserName = userName }));

        var groups = await PollUntil(
            async () => ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = userName })).Groups ?? []),
            gs => gs!.Any(g => g.GroupName == groupName));
        Ensure(groups!.Any(g => g.GroupName == groupName), "any((g['GroupName'] == group_name for g in groups))");

        var missingGroup = FidelityContext.UniqueName("sim2real-nonexistent-group-");
        var (code, message) = await Error(() => iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = missingGroup, UserName = userName }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The group with name {missingGroup} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 15.0, double intervalS = 1.0)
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

        throw Fail($"condition not met within {timeoutS}s; last={Py.Str(last)}");
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
