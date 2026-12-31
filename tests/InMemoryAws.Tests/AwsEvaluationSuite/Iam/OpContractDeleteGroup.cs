// Translated from behavioral/iam/check_op_contract_delete_group.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteGroup</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteGroup
{
    private const string DenyAllPolicyArn = "arn:aws:iam::aws:policy/AWSDenyAll";

    /// <summary>
    /// DeleteGroup removes an empty group; DeleteConflict when it still has an attached policy.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteGroup")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // success path
        var groupName = FidelityContext.UniqueName("sim2real-behav-grp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        Ensure(((await Listed(iam)).Select(g => g.GroupName).ToList()).Contains(groupName), "group_name in [g['GroupName'] for g in _listed(iam)]");
        var resp = await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName });
        Ensure((int)resp.HttpStatusCode == 200, "resp['ResponseMetadata']['HTTPStatusCode'] == 200");
        // substantive state check: the group is actually gone from the account's group list,
        // not merely that the call returned 200
        List<string> remainingNames = (await Listed(iam)).Select(g => g.GroupName).ToList();
        Ensure(!remainingNames.Contains(groupName), "deleted group still present in ListGroups");
        var (code, message) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName }));
        Ensure(code == "NoSuchEntity", $"expected group gone, got {code}");
        var expected = $"The group with name {groupName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // error boundary: group with an attached managed policy cannot be deleted
        var conflictGroup = FidelityContext.UniqueName("sim2real-behav-grp-conflict-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = conflictGroup });
        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = conflictGroup, PolicyArn = DenyAllPolicyArn });

        async Task Cleanup()
        {
            try
            {
                await iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = conflictGroup, PolicyArn = DenyAllPolicyArn });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            try
            {
                await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = conflictGroup });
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

        var (conflictCode, conflictMessage) = await Error(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = conflictGroup }));
        Ensure(conflictCode == "DeleteConflict", $"expected DeleteConflict, got {conflictCode}");
        var expectedConflict = "Cannot delete entity, must detach all policies first.";
        Ensure(conflictMessage == expectedConflict, $"expected message {Py.Repr(expectedConflict)}, got {Py.Repr(conflictMessage)}");

        // the group must still exist, still holding the attached policy, after the rejected delete
        var stillThere = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = conflictGroup })).Group;
        Ensure(stillThere.GroupName == conflictGroup, "conflict group vanished after a rejected delete");
        var attached = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = conflictGroup })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Contains(DenyAllPolicyArn), "attached policy missing after a rejected delete");

        // once the conflict is resolved, the identical DeleteGroup call must now succeed
        await iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = conflictGroup, PolicyArn = DenyAllPolicyArn });
        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = conflictGroup });
        List<string> resolvedNames = (await Listed(iam)).Select(g => g.GroupName).ToList();
        Ensure(!resolvedNames.Contains(conflictGroup), "resolved-and-deleted group still present in ListGroups");
        var (resolvedCode, resolvedMessage) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = conflictGroup }));
        Ensure(resolvedCode == "NoSuchEntity", $"expected group gone after resolved delete, got {resolvedCode}");
        var expectedResolved = $"The group with name {conflictGroup} cannot be found.";
        Ensure(resolvedMessage == expectedResolved, $"expected message {Py.Repr(expectedResolved)}, got {Py.Repr(resolvedMessage)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// Every item an IAM listing returns, across all pages.
    /// </summary>
    private static async Task<List<Group>> Listed(AmazonIdentityManagementServiceClient iam)
    {
        var found = new List<Group>();
        await foreach (var page in iam.Paginators.ListGroups(new ListGroupsRequest()).Responses)
        {
            foreach (var item in (page.Groups ?? []))
            {
                found.Add(item);
            }
        }

        return found;
    }
}
