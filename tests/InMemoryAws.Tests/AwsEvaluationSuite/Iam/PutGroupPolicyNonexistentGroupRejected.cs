// Translated from behavioral/iam/check_put_group_policy_nonexistent_group_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-group-policy-nonexistent-group-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutGroupPolicyNonexistentGroupRejected
{
    private static readonly string PolicyDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// PutGroupPolicy rejects a GroupName that names no group with NoSuchEntity, creating no policy; the
    /// identical call against a real, existing group succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.put-group-policy-nonexistent-group-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var bogusGroup = FidelityContext.UniqueName("sim2real-grp-never-created-");

        var (code, message) = await Error(() => iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
        {
            GroupName = bogusGroup,
            PolicyName = "probe",
            PolicyDocument = PolicyDoc,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The group with name {bogusGroup} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Effect absent: no group was fabricated by the rejected PutGroupPolicy.
        var (groupCode, groupMessage) = await Error(() => iam.GetGroupAsync(new GetGroupRequest { GroupName = bogusGroup }));
        Ensure(groupCode == "NoSuchEntity", $"a rejected PutGroupPolicy must not have created the group, got {groupCode}");
        var expectedGroupMessage = $"The group with name {bogusGroup} cannot be found.";
        Ensure(groupMessage == expectedGroupMessage, $"expected message {Py.Repr(expectedGroupMessage)}, got {Py.Repr(groupMessage)}");

        // Positive control: the identical call against a real, existing group succeeds.
        var realGroup = FidelityContext.UniqueName("sim2real-grp-real-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = realGroup });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = realGroup }));
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = realGroup, PolicyName = "probe", PolicyDocument = PolicyDoc });
        ctx.OnCleanup(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = realGroup, PolicyName = "probe" }));
        var names = ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = realGroup })).PolicyNames ?? []);
        Ensure(names.SequenceEqual(["probe"]), $"expected the inline policy to be stored, got {Py.Repr(names)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. An unexpected SUCCESS raises,
    /// because an emulator ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects PutGroupPolicy on a group that was never created, but it SUCCEEDED and returned {Py.Repr(result)}");
}
