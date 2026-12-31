// Translated from behavioral/iam/check_malformed_json_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.malformed-json-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class MalformedJsonPolicy
{
    private const string ErrMalformedPolicy = "MalformedPolicyDocument";

    private static readonly string ValidPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// CreatePolicy with syntactically invalid JSON raises MalformedPolicyDocument and persists nothing,
    /// against a positive control proving the same call succeeds with valid JSON.
    /// </summary>
    [Test]
    [DisplayName("iam.malformed-json-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // Positive control: the identical call, with a syntactically valid document, succeeds.
        var goodName = FidelityContext.UniqueName("sim2real-behav-pol-good-");
        var goodArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = goodName, PolicyDocument = ValidPolicy })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = goodArn }));
        Ensure(
            (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = goodArn })).Policy.PolicyName == goodName,
            $"positive control: a syntactically valid PolicyDocument must create a real, readable policy at {Py.Repr(goodArn)}");

        // Break exactly one thing: syntactically invalid JSON in the same field.
        var badName = FidelityContext.UniqueName("sim2real-behav-pol-bad-");
        var (code, message) = await Error(() => iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = badName,
            PolicyDocument = "not valid json {{{",
        }));
        Ensure(code == ErrMalformedPolicy, $"Expected {ErrMalformedPolicy}, got {Py.Repr(code)}");
        Ensure(
            message == "Syntax errors in policy.",
            $"the malformed document must be refused with AWS's exact message 'Syntax errors in policy.'; got {Py.Repr(message)}");

        // Effect absent, via an independent read at the destination: no policy was persisted under the
        // name the rejected call would have used.
        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var badArn = $"arn:aws:iam::{accountId}:policy/{badName}";
        var (codeGet, messageGet) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = badArn }));
        Ensure(
            codeGet == "NoSuchEntity",
            $"rejected CreatePolicy must not persist a policy: GetPolicy({Py.Repr(badArn)}) expected NoSuchEntity, got {Py.Repr(codeGet)}");
        var expectedMissing = $"Policy {badArn} was not found.";
        Ensure(
            messageGet == expectedMissing,
            $"GetPolicy on the never-created ARN must carry AWS's exact message {Py.Repr(expectedMissing)}; got {Py.Repr(messageGet)}");
    }

    /// <summary>
    /// `(code, message)` of a call real AWS refuses; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");
}
