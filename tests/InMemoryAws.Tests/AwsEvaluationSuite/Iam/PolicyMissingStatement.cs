// Translated from behavioral/iam/check_policy_missing_statement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-missing-statement</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyMissingStatement
{
    private const string ErrMalformedPolicy = "MalformedPolicyDocument";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    private static readonly string ValidDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = "*" }),
    });

    /// <summary>
    /// CreatePolicy with missing Statement field raises MalformedPolicyDocument and persists nothing, while
    /// a well-formed policy document on the same account is unaffected.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-missing-statement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // positive control: a well-formed document succeeds on the same wiring.
        var controlName = FidelityContext.UniqueName("sim2real-behav-pol-ctrl-");
        var controlArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = controlName, PolicyDocument = ValidDoc })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = controlArn }));
        var gotControl = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = controlArn })).Policy;
        Ensure(gotControl.PolicyName == controlName, $"positive control did not persist: {Py.Repr(gotControl)}");

        // negative: missing Statement field
        var badName = FidelityContext.UniqueName("sim2real-behav-pol-");
        var badDoc = Dumps(new JsonObject { ["Version"] = "2012-10-17" });
        var (code, message) = await ErrCode(() => iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = badName, PolicyDocument = badDoc }));
        Ensure(code == ErrMalformedPolicy, $"Expected {ErrMalformedPolicy}, got {Py.Repr(code)}");
        Ensure(message == "Syntax errors in policy.", $"expected the exact MalformedPolicyDocument message AWS returns, got {Py.Repr(message)}");

        // effect absent: the rejected policy never exists at its deterministic ARN, read via an
        // independent operation (GetPolicy, not CreatePolicy's own response).
        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var badArn = $"arn:aws:iam::{accountId}:policy/{badName}";
        var (codeGet, messageGet) = await ErrCode(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = badArn }));
        Ensure(codeGet == ErrNoSuchEntity, $"rejected CreatePolicy must not persist a policy: GetPolicy returned {Py.Repr(codeGet)}");
        Ensure(messageGet == $"Policy {badArn} was not found.", $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(messageGet)}");
    }

    private static Task<(string Code, string Message)> ErrCode(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected the call to raise a ClientError, but it succeeded");
}
