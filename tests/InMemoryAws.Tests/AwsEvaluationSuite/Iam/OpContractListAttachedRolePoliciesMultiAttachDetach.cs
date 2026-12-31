// Translated from behavioral/iam/check_op_contract_list_attached_role_policies_multi_attach_detach.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-attached-role-policies-multi-attach-detach</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListAttachedRolePoliciesMultiAttachDetach
{
    /// <summary>
    /// ListAttachedRolePolicies lists both attached managed policies and, after one detach, only the other;
    /// a nonexistent role name fails with NoSuchEntity and its exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-attached-role-policies-multi-attach-detach")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-role-");
        JsonNode? trustDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trustDoc) });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        };
        var policyArnA = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-policy-a-"),
            PolicyDocument = Dumps(policyDoc),
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArnA }));
        var policyArnB = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-policy-b-"),
            PolicyDocument = Dumps(policyDoc),
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArnB }));

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArnA });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArnA }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArnB });
        ctx.OnCleanup(() => Ignore(
            () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArnB }),
            "NoSuchEntity"));

        var resp = await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName });
        var arns = (resp.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(
            arns.SetEquals([policyArnA, policyArnB]),
            $"expected both attached policies {{{Py.Repr(policyArnA)}, {Py.Repr(policyArnB)}}}, got {Py.Repr(arns)}");

        // detaching one policy is reflected on the very next call, the other is untouched
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArnB });
        var resp2 = await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName });
        var arns2 = (resp2.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(
            arns2.SetEquals([policyArnA]),
            $"expected only {Py.Repr(policyArnA)} to remain attached after detaching {Py.Repr(policyArnB)}, got {Py.Repr(arns2)}");

        var missingRole = FidelityContext.UniqueName("sim2real-missing-role-");
        var (code, message) = await Error(() => iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = missingRole }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {Py.Repr(code)}");
        var expected = $"The role with name {missingRole} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // positive control: the real role's remaining attachment is unaffected by the failed probe
        var resp3 = await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName });
        var finalArns = (resp3.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(
            finalArns.SetEquals([policyArnA]),
            $"expected {Py.Repr(policyArnA)} still attached after the failed NoSuchEntity probe on {Py.Repr(missingRole)}, got {Py.Repr(finalArns)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error code. An unexpected SUCCESS raises, because an emulator
    /// ACCEPTING a call real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
