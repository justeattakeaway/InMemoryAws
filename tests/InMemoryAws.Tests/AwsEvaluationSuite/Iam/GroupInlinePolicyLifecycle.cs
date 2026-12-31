// Translated from behavioral/iam/check_group_inline_policy_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.group-inline-policy-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class GroupInlinePolicyLifecycle
{
    /// <summary>
    /// Group inline policy put-&gt;visible-in-get/list-&gt;deleted-&gt;absent transitions.
    /// </summary>
    [Test]
    [DisplayName("iam.group-inline-policy-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-behav-inlinegroup-");
        var policyName = FidelityContext.UniqueName("sim2real-behav-inlinepolicy-");

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
        {
            GroupName = groupName,
            PolicyName = policyName,
            PolicyDocument = Dumps(policyDoc),
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = groupName, PolicyName = policyName }),
            "NoSuchEntity"));

        var got = await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = groupName, PolicyName = policyName });
        Ensure(
            Py.Equal(Document(got.PolicyDocument)!["Statement"]![0]!["Action"], "s3:ListAllMyBuckets"),
            $"expected the put document's Action to round-trip through GetGroupPolicy, got {Py.Repr(Document(got.PolicyDocument))}");

        var names = ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = groupName })).PolicyNames ?? []);
        Ensure(names.Contains(policyName), $"expected {Py.Repr(policyName)} in ListGroupPolicies {Py.Repr(names)} after PutGroupPolicy");

        await iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = groupName, PolicyName = policyName });

        var namesAfter = ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = groupName })).PolicyNames ?? []);
        Ensure(
            !namesAfter.Contains(policyName),
            $"expected {Py.Repr(policyName)} gone from ListGroupPolicies {Py.Repr(namesAfter)} after DeleteGroupPolicy");
        var (mutateCode, mutateMessage) = await Error(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest
        {
            GroupName = groupName,
            PolicyName = policyName,
        }));
        Ensure(
            mutateCode == "NoSuchEntity",
            $"DeleteGroupPolicy on the already-deleted policy: expected NoSuchEntity, got {Py.Repr(mutateCode)}: {Py.Repr(mutateMessage)}");
        var expected = $"The group policy with name {policyName} cannot be found.";
        Ensure(mutateMessage == expected, $"DeleteGroupPolicy NoSuchEntity message: expected {Py.Repr(expected)}, got {Py.Repr(mutateMessage)}");

        var (readCode, readMessage) = await Error(() => iam.GetGroupPolicyAsync(new GetGroupPolicyRequest
        {
            GroupName = groupName,
            PolicyName = policyName,
        }));
        Ensure(
            readCode == "NoSuchEntity",
            $"GetGroupPolicy on the deleted policy: expected NoSuchEntity, got {Py.Repr(readCode)}: {Py.Repr(readMessage)}");
        expected = $"The group policy with name {policyName} cannot be found.";
        Ensure(readMessage == expected, $"GetGroupPolicy NoSuchEntity message: expected {Py.Repr(expected)}, got {Py.Repr(readMessage)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError but the call succeeded with {Py.Repr(result)}");
}
