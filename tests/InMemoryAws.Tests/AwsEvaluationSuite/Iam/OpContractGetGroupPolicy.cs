// Translated from behavioral/iam/check_op_contract_get_group_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-getGroupPolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractGetGroupPolicy
{
    /// <summary>
    /// GetGroupPolicy returns the exact inline policy document that was written with PutGroupPolicy; a
    /// policy name that was never attached to the group is rejected.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-getGroupPolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-iam-ggp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));
        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
        };
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = groupName, PolicyName = "inline", PolicyDocument = Dumps(policyDoc) });
        ctx.OnCleanup(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = groupName, PolicyName = "inline" }));

        var resp = await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = groupName, PolicyName = "inline" });
        Ensure(resp.GroupName == groupName, $"expected GroupName {Py.Repr(groupName)}, got {Py.Repr(resp.GroupName)}");
        Ensure(resp.PolicyName == "inline", $"expected PolicyName 'inline', got {Py.Repr(resp.PolicyName)}");
        Ensure(Py.Equal(Document(resp.PolicyDocument)!["Statement"]![0]!["Action"], "s3:ListBucket"), Py.Repr(Document(resp.PolicyDocument)));

        // positive control already exercised above; now confirm the negative boundary:
        // a policy name that was never attached to this (real, existing) group is rejected.
        // IAM's wire-level Code for this shape is "NoSuchEntity" (the modeled exception
        // class name "NoSuchEntityException" is not the on-the-wire Code).
        var (code, message) = await Error(() => iam.GetGroupPolicyAsync(new GetGroupPolicyRequest
        {
            GroupName = groupName,
            PolicyName = "does-not-exist",
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {Py.Repr(code)}");
        var expected = "The group policy with name does-not-exist cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it raises, else raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected rejection, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
