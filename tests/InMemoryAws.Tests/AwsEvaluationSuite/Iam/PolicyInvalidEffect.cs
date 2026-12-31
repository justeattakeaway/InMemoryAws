// Translated from behavioral/iam/check_policy_invalid_effect.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-invalid-effect</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyInvalidEffect
{
    private const string ErrMalformedPolicy = "MalformedPolicyDocument";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// CreatePolicy with an Effect other than Allow/Deny fails MalformedPolicyDocument and persists
    /// nothing, while the same statement with Effect=Allow is accepted.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-invalid-effect")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var goodName = FidelityContext.UniqueName("sim2real-behav-pol-good-");
        var goodArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = goodName, PolicyDocument = Statement("Allow") })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = goodArn }));
        Ensure(
            goodArn == $"arn:aws:iam::{accountId}:policy/{goodName}",
            $"positive control: expected a policy ARN for {goodName}, got {Py.Repr(goodArn)}");

        var badName = FidelityContext.UniqueName("sim2real-behav-pol-bad-");
        var badArn = $"arn:aws:iam::{accountId}:policy/{badName}";
        ctx.OnCleanup(() => BestEffortDeletePolicy(iam, badArn));

        string? message = null;
        string? code = null;
        try
        {
            await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = badName, PolicyDocument = Statement("Maybe") });
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrMalformedPolicy, $"Expected {ErrMalformedPolicy}, got {Py.Repr(code)}");
        Ensure(message == "Syntax errors in policy.", $"expected the exact MalformedPolicyDocument message AWS returns, got {Py.Repr(message)}");

        string? absentCode = null;

        string absentMessage = "";
        try
        {
            await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = badArn });
        }
        catch (AmazonServiceException exc)
        {
            absentCode = exc.ErrorCode;
            absentMessage = exc.Message;
        }

        Ensure(absentCode == ErrNoSuchEntity, $"rejected CreatePolicy must not persist a policy at {badArn}, get_policy gave {Py.Repr(absentCode)}");
        Ensure(
            absentMessage == $"Policy {badArn} was not found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(absentMessage)}");
    }

    private static string Statement(JsonNode? effect)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = effect?.DeepClone(),
                ["Action"] = "iam:GetUser",
                ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
            }),
        });
    }

    private static async Task BestEffortDeletePolicy(AmazonIdentityManagementServiceClient iam, string policyArn)
    {
        try
        {
            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
