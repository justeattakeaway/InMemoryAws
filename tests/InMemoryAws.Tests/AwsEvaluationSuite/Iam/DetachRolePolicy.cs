// Translated from behavioral/iam/check_detach_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.detach-role-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DetachRolePolicy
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
    /// DetachRolePolicy removes the attachment; a repeat detach on the same pair is NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.detach-role-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
            Tags = [new Tag { Key = "sim2real-behav", Value = "detach-role-policy" }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
            Tags = [new Tag { Key = "sim2real-behav", Value = "detach-role-policy" }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn });

        async Task DetachIfAttached(string? r = null, string? p = null)
        {
            r ??= role;
            p ??= arn;
            try
            {
                await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = r, PolicyArn = p });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DetachIfAttached());

        var before = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(before.Contains(arn), $"expected {arn} attached before detach, got {Py.Repr(before)}");

        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn });
        var after = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(!after.Contains(arn), $"expected {arn} absent from attached policies after detach, got {Py.Repr(after)}");

        var succeeded1 = false;
        try
        {
            await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn });
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            var code = exc.ErrorCode;
            Ensure(code == "NoSuchEntity", $"expected NoSuchEntity detaching an already-detached policy, got {code}");
            var msg = exc.Message;
            Ensure(msg == $"Policy {arn} was not found.", $"unexpected error message {Py.Repr(msg)}");
        }

        if (succeeded1)
        {
            throw Fail("expected NoSuchEntity detaching an already-detached policy, got success");
        }
    }
}
