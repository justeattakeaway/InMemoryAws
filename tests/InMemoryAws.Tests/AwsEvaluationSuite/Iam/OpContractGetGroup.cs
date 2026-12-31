// Translated from behavioral/iam/check_op_contract_get_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-getGroup</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractGetGroup
{
    private const string Check = "op-contract-getGroup";

    /// <summary>
    /// GetGroup returns exactly the membership set after AddUserToGroup; a nonexistent group name is
    /// rejected with NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-getGroup")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-iam-ggrp-");
        var userName = FidelityContext.UniqueName("sim2real-iam-gguser-");
        // IAM groups have no Tags param on CreateGroup and no TagGroup API at all; the user is
        // taggable and is tagged below.
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = groupName, UserName = userName });
        ctx.OnCleanup(() => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = groupName, UserName = userName }));

        var resp = await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName });
        Ensure(resp.Group.GroupName == groupName, Py.Repr(resp.Group));
        List<string> userNames = (resp.Users ?? []).Select(u => u.UserName).ToList();
        Ensure(userNames.SequenceEqual([userName]), Py.Repr(userNames));

        // IAM's wire-level Code for this shape is "NoSuchEntity" (the modeled exception
        // class name "NoSuchEntityException" is not the on-the-wire Code).
        var missing = FidelityContext.UniqueName("sim2real-nope-");
        var (code, message) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = missing }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {Py.Repr(code)}");
        var expected = $"The group with name {missing} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it raises, else raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
