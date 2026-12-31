// Translated from behavioral/iam/check_list_groups_includes_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-groups-includes-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListGroupsIncludesCreated
{
    /// <summary>
    /// ListGroups includes a group we just created, with matching identity fields; after DeleteGroup it is
    /// gone from both ListGroups and GetGroup.
    /// </summary>
    [Test]
    [DisplayName("iam.list-groups-includes-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-grp-");
        var created = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = name, Path = "/" })).Group;

        async Task Cleanup()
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

        ctx.OnCleanup(Cleanup);

        var paginator = iam;
        Group? match = null;

        await foreach (var page in paginator.Paginators.ListGroups(new ListGroupsRequest()).Responses)
        {
            foreach (var group in (page.Groups ?? []))
            {
                if (group!.GroupName == name)
                {
                    match = group;
                    break;
                }
            }

            if (match is not null)
            {
                break;
            }
        }

        Ensure(match is not null, $"Group {name} not found in ListGroups");
        Ensure(match!.Arn == created.Arn, $"Arn mismatch: {match!.Arn} != {created.Arn}");
        Ensure(match!.GroupId == created.GroupId, $"GroupId mismatch: {match!.GroupId} != {created.GroupId}");

        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name });
        var (code, message) = await ErrCode(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = name }));
        Ensure(code == "NoSuchEntity", $"expected group gone after delete, got {code}");
        var expectedMessage = $"The group with name {name} cannot be found.";
        Ensure(
            message == expectedMessage,
            $"GetGroup on the deleted group must carry AWS's exact message {Py.Repr(expectedMessage)}; got {Py.Repr(message)}");

        var namesAfter = new List<string>();
        await foreach (var page in iam.Paginators.ListGroups(new ListGroupsRequest()).Responses)
        {
            foreach (var g in (page.Groups ?? []))
            {
                namesAfter.Add(g.GroupName);
            }
        }

        Ensure(!namesAfter.Contains(name), $"deleted group {name} still present in ListGroups");
    }

    /// <summary>
    /// `(code, message)` of a call real AWS refuses; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> ErrCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");
}
