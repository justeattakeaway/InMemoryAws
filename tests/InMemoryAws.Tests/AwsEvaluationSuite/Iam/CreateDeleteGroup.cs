// Translated from behavioral/iam/check_create_delete_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-delete-group</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateDeleteGroup
{
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// CreateGroup -&gt; DeleteGroup: GetGroup and a second DeleteGroup on the same name both return
    /// NoSuchEntity, and recreating that freed name mints a genuinely new GroupId rather than resurrecting
    /// the deleted one.
    /// </summary>
    [Test]
    [DisplayName("iam.create-delete-group")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-grp-");
        var created = await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = name, Path = "/" });
        var groupId = created.Group.GroupId;
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name }));
        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name });

        var missingGroup = $"The group with name {name} cannot be found.";
        var (getCode, getMsg) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = name }));
        Ensure(getCode == ErrNoSuchEntity, $"GetGroup: expected {ErrNoSuchEntity}, got {getCode}");
        Ensure(getMsg == missingGroup, $"GetGroup message: {Py.Repr(getMsg)}");

        var (deleteCode, deleteMsg) = await Error(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name }));
        Ensure(deleteCode == ErrNoSuchEntity, $"DeleteGroup on an already-deleted group: expected {ErrNoSuchEntity}, got {deleteCode}");
        Ensure(deleteMsg == missingGroup, $"DeleteGroup on an already-deleted group message: {Py.Repr(deleteMsg)}");

        var recreated = await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = name, Path = "/" });
        Ensure(recreated.Group.GroupId != groupId, "recreating a freed group name must mint a new GroupId, not resurrect the old one");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it must raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call succeeded with {Py.Repr(result)}");
}
