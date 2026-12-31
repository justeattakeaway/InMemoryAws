// Translated from behavioral/iam/check_policy_missing_action.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-missing-action</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyMissingAction
{
    private const string Check = "policy-missing-action";

    private const string ErrMalformedPolicy = "MalformedPolicyDocument";
    private const string ErrNotFound = "NoSuchEntity";

    /// <summary>
    /// CreatePolicy with a Statement missing Action/NotAction fails MalformedPolicyDocument and persists
    /// nothing, while the same document with Action is accepted.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-missing-action")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var goodName = FidelityContext.UniqueName("sim2real-behav-pol-good-");
        var goodDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:GetUser",
                ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
            }),
        });
        var goodArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = goodName,
            PolicyDocument = goodDoc,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = goodArn }));
        var got = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = goodArn })).Policy.PolicyName;
        Ensure(got == goodName, $"positive control: expected {goodName} to exist, got {Py.Repr(got)}");

        var badName = FidelityContext.UniqueName("sim2real-behav-pol-");
        var badDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*" }),
        });

        string? message = null;
        string? code = null;
        try
        {
            var resp = await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = badName,
                PolicyDocument = badDoc,
                Tags = [new IamTag { Key = "sim2real", Value = Check }],
            });
            var arn = resp.Policy.Arn;
            ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrMalformedPolicy, $"Expected {ErrMalformedPolicy}, got {Py.Repr(code)}");
        Ensure(
            message == "Policy statement must contain actions.",
            $"expected the exact MalformedPolicyDocument message AWS returns, got {Py.Repr(message)}");

        var badArn = $"arn:aws:iam::{accountId}:policy/{badName}";

        string? notFoundMessage = null;
        string? notFoundCode = null;
        try
        {
            await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = badArn });
            notFoundCode = null;
            notFoundMessage = null;
        }
        catch (AmazonServiceException exc)
        {
            notFoundCode = exc.ErrorCode;
            notFoundMessage = exc.Message;
        }

        Ensure(
            notFoundCode == ErrNotFound,
            $"rejected CreatePolicy must not persist a policy: expected {ErrNotFound} on an independent read, got {Py.Repr(notFoundCode)}");
        Ensure(
            notFoundMessage == $"Policy {badArn} was not found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(notFoundMessage)}");
    }
}
