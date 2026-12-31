// Translated from behavioral/iam/check_put_group_policy_overwrite_replaces_the_prior_document.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-group-policy-overwrite-replaces-the-prior-document</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutGroupPolicyOverwriteReplacesThePriorDocument
{
    /// <summary>
    /// A second PutGroupPolicy under the same PolicyName replaces the stored document whole; GetGroupPolicy
    /// reflects only the new statement, never a merge of the two.
    /// </summary>
    [Test]
    [DisplayName("iam.put-group-policy-overwrite-replaces-the-prior-document")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-behav-pgp-group-");
        var policyName = "sim2real-behav-pgp-inline";

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        JsonNode? docV1 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "First",
                ["Effect"] = "Allow",
                ["Action"] = "s3:ListBucket",
                ["Resource"] = "*",
            }),
        };
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = groupName, PolicyName = policyName, PolicyDocument = Dumps(docV1) });
        ctx.OnCleanup(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = groupName, PolicyName = policyName }));

        JsonNode? gotV1 = Document((await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = groupName, PolicyName = policyName })).PolicyDocument);
        var sidsV1 = gotV1!["Statement"]!.AsArray().Select(s => s!["Sid"]!.GetValue<string>()).ToHashSet();
        Ensure(sidsV1.SetEquals(["First"]), $"expected only the first statement, got {Py.Repr(sidsV1)}");

        JsonNode? docV2 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "Second",
                ["Effect"] = "Deny",
                ["Action"] = "s3:DeleteBucket",
                ["Resource"] = "*",
            }),
        };
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = groupName, PolicyName = policyName, PolicyDocument = Dumps(docV2) });

        JsonNode? gotV2 = Document((await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = groupName, PolicyName = policyName })).PolicyDocument);
        var sidsV2 = gotV2!["Statement"]!.AsArray().Select(s => s!["Sid"]!.GetValue<string>()).ToHashSet();
        Ensure(
            sidsV2.SetEquals(["Second"]),
            $"PutGroupPolicy on an existing name must replace the document whole, not merge statements; expected only 'Second', got {Py.Repr(sidsV2)}");

        var names = ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = groupName })).PolicyNames ?? []);
        Ensure(names.SequenceEqual([policyName]), $"expected exactly one inline policy name, got {Py.Repr(names)}");
    }
}
