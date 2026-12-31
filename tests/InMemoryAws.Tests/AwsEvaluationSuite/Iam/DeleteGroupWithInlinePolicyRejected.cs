// Translated from behavioral/iam/check_delete_group_with_inline_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-group-with-inline-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteGroupWithInlinePolicyRejected
{
    private static readonly string PolicyDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// DeleteGroup is rejected with DeleteConflict while the group still owns an inline policy.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-group-with-inline-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-conflictgroup-");
        var policyName = FidelityContext.UniqueName("sim2real-conflictpolicy-");

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => SafeDeleteGroup(iam, groupName));

        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = groupName, PolicyName = policyName, PolicyDocument = PolicyDoc });
        ctx.OnCleanup(() => SafeDeleteGroupPolicy(iam, groupName, policyName));

        var (code, message) = await Error(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));
        Ensure(code == "DeleteConflict", $"expected DeleteConflict deleting a group with an inline policy, got {code}");
        var expected = "Cannot delete entity, must delete policies first.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // the group must still exist, untouched, after the rejected delete
        var stillThere = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Group;
        Ensure(stillThere.GroupName == groupName, $"expected {groupName} to still exist after the rejected delete, got {Py.Repr(stillThere)}");
        var remainingPolicies = ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = groupName })).PolicyNames ?? []);
        Ensure(
            remainingPolicies.Contains(policyName),
            $"expected inline policy {policyName} to survive the rejected delete, got {Py.Repr(remainingPolicies)}");

        // once the inline policy is removed, DeleteGroup must now succeed
        await iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = groupName, PolicyName = policyName });
        await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName });
        var (codeAfter, messageAfter) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName }));
        Ensure(codeAfter == "NoSuchEntity", $"expected NoSuchEntity after successful delete, got {codeAfter}");
        var expectedGone = $"The group with name {groupName} cannot be found.";
        Ensure(messageAfter == expectedGone, $"expected message {Py.Repr(expectedGone)}, got {Py.Repr(messageAfter)}");
    }

    private static async Task SafeDeleteGroup(AmazonIdentityManagementServiceClient iam, string groupName)
    {
        try
        {
            await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static async Task SafeDeleteGroupPolicy(AmazonIdentityManagementServiceClient iam, string groupName, string policyName)
    {
        try
        {
            await iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = groupName, PolicyName = policyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
