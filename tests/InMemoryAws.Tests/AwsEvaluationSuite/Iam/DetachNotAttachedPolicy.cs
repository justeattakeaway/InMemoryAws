// Translated from behavioral/iam/check_detach_not_attached_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.detach-not-attached-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DetachNotAttachedPolicy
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

    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DetachRolePolicy succeeds for an attached policy (positive control); the identical call for a policy
    /// that was never attached to the role raises NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.detach-not-attached-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var attachedArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-attached-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = attachedArn }));
        var unattachedArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-unattached-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = unattachedArn }));

        // positive control: DetachRolePolicy succeeds for a policy that is genuinely attached
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = attachedArn });
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = attachedArn });
        var stillAttached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(!stillAttached.Contains(attachedArn), $"expected {attachedArn} detached, still attached: {Py.Repr(stillAttached)}");

        // negative: the identical call for a policy never attached to this role is rejected
        string? message = null;
        string? code = null;
        try
        {
            await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = unattachedArn });
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrNoSuchEntity, $"Expected {ErrNoSuchEntity}, got {Py.Repr(code)}");
        Ensure(message == $"Policy {unattachedArn} was not found.", $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(message)}");
    }
}
