// Translated from behavioral/iam/check_op_contract_create_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-create-group</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractCreateGroup
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string EntityPath = "/should-not-apply/";

    /// <summary>
    /// CreateGroup: success-path returns a Group with the requested name, default Path, and a well-formed
    /// Arn; error boundary is EntityAlreadyExistsException for a duplicate GroupName.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-create-group")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var groupName = FidelityContext.UniqueName("sim2real-group-");
        var created = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName })).Group;
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        Ensure(created.GroupName == groupName, $"CreateGroup echoed GroupName={Py.Repr(created.GroupName)}, expected {Py.Repr(groupName)}");
        Ensure(created.Path == "/", $"expected default Path '/', got {Py.Repr(created.Path)}");
        Ensure(
            created.Arn.EndsWith($":group/{groupName}", StringComparison.Ordinal),
            $"Arn {Py.Repr(created.Arn)} does not end with :group/{groupName}");

        var fetched = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Group;
        Ensure(fetched.GroupName == groupName, $"GetGroup GroupName {Py.Repr(fetched.GroupName)} != {Py.Repr(groupName)}");
        Ensure(fetched.GroupId == created.GroupId, $"GetGroup id {Py.Repr(fetched.GroupId)} != CreateGroup id {Py.Repr(created.GroupId)}");

        // A different Path on the duplicate attempt: an upsert-style emulator that accepts the
        // duplicate as a silent update would leak through here even though the id equality check
        // above cannot detect it (the id never changes on an in-place update).
        var (code, message) = await Error(() => iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName, Path = EntityPath }));
        Ensure(code == "EntityAlreadyExists", $"expected EntityAlreadyExists for duplicate GroupName, got {code}");
        var expected = $"Group with name {groupName} already exists.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var unaffected = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Group;
        Ensure(
            unaffected.GroupId == created.GroupId,
            $"rejected duplicate create must not replace the original: id was {Py.Repr(created.GroupId)}, now {Py.Repr(unaffected.GroupId)}");
        Ensure(
            unaffected.Path == "/",
            $"rejected duplicate create (Path='/should-not-apply/') must not change the original's path: now {Py.Repr(unaffected.Path)}");
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
