// Translated from behavioral/iam/check_op_contract_list_attached_user_policies_multi_attach_detach.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-attached-user-policies-multi-attach-detach</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListAttachedUserPoliciesMultiAttachDetach
{
    private const string Check = "op-contract-list-attached-user-policies-multi-attach-detach";

    /// <summary>
    /// ListAttachedUserPolicies lists every attached managed policy, a detach shows on the next call
    /// without disturbing the other, and a nonexistent user is rejected with NoSuchEntity. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListAttachedUserPolicies.html
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-attached-user-policies-multi-attach-detach")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        List<Tag> resourceTags = [new Tag { Key = "sim2real", Value = Check }];

        var userName = FidelityContext.UniqueName("sim2real-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = resourceTags });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
        };
        var policyArnA = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-policy-a-"),
            PolicyDocument = Dumps(policyDoc),
            Tags = resourceTags,
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArnA }));
        var policyArnB = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-policy-b-"),
            PolicyDocument = Dumps(policyDoc),
            Tags = resourceTags,
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArnB }));

        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = userName, PolicyArn = policyArnA });
        ctx.OnCleanup(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = policyArnA }));
        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = userName, PolicyArn = policyArnB });
        ctx.OnCleanup(() => Ignore(
            () => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = policyArnB }),
            "NoSuchEntity"));

        var resp = await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName });
        var arns = (resp.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(arns.SetEquals([policyArnA, policyArnB]), Py.Repr(arns));

        await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = policyArnB });
        var resp2 = await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName });
        var arns2 = (resp2.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(arns2.SetEquals([policyArnA]), Py.Repr(arns2));

        var missingUser = FidelityContext.UniqueName("sim2real-missing-user-");
        var (code, message) = await Error(() => iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = missingUser }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {Py.Repr(code)}");
        var expected = $"The user with name {missingUser} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // The failed probe must leave the real user's remaining attachment unaffected.
        var resp3 = await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName });
        var arns3 = (resp3.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(arns3.SetEquals([policyArnA]), Py.Repr(arns3));
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a rejection, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
