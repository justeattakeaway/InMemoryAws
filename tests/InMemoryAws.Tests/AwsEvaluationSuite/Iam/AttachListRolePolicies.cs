// Translated from behavioral/iam/check_attach_list_role_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.attach-list-role-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttachListRolePolicies
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly string MinimalPolicyDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetUser",
            ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
        }),
    });

    /// <summary>
    /// AttachRolePolicy -&gt; ListAttachedRolePolicies shows the attachment, and DetachRolePolicy removes
    /// it from that same independent read.
    /// </summary>
    [Test]
    [DisplayName("iam.attach-list-role-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn }));
        var resp = await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role });
        var attachedArns = (resp.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attachedArns.Contains(arn), $"expected {arn} in ListAttachedRolePolicies after AttachRolePolicy, got {Py.Repr(attachedArns)}");

        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn });
        var resp2 = await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role });
        var attachedArns2 = (resp2.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(
            !attachedArns2.Contains(arn),
            $"expected {arn} absent from ListAttachedRolePolicies after DetachRolePolicy, still found in {Py.Repr(attachedArns2)}");
    }
}
