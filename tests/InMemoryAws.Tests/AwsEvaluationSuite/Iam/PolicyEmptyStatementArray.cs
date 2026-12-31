// Translated from behavioral/iam/check_policy_empty_statement_array.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-empty-statement-array</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyEmptyStatementArray
{
    private const string ErrMalformedPolicy = "MalformedPolicyDocument";

    /// <summary>
    /// CreatePolicy with empty Statement array raises MalformedPolicyDocument.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-empty-statement-array")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // Positive control: a well-formed document must succeed on this account/credentials, so
        // the rejection below is attributable to the empty Statement array specifically, not to
        // every CreatePolicy call.
        var goodDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = "*" }),
        });
        var goodName = FidelityContext.UniqueName("sim2real-behav-pol-ctrl-");
        var goodArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = goodName, PolicyDocument = goodDoc })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = goodArn }));
        var controlName = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = goodArn })).Policy.PolicyName;
        Ensure(
            controlName == goodName,
            $"positive control: well-formed CreatePolicy must succeed and be independently readable back before the empty-Statement rejection below can be attributed to it; got {Py.Repr(controlName)}");

        var badDoc = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray() });

        string? message = null;
        string? code = null;
        try
        {
            await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
                PolicyDocument = badDoc,
            });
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
    }
}
