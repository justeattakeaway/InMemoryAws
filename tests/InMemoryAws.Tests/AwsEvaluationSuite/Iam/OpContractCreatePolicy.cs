// Translated from behavioral/iam/check_op_contract_create_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-create-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractCreatePolicy
{
    private static readonly string ValidDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
    });

    /// <summary>
    /// CreatePolicy: success-path creates version v1 as the default version; error boundary is
    /// MalformedPolicyDocumentException for syntactically invalid JSON, and the rejected policy must not be
    /// persisted under its own name.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-create-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var policyName = FidelityContext.UniqueName("sim2real-policy-");
        var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = ValidDocument,
            Tags = [new Tag { Key = "sim2real", Value = "op-contract-create-policy" }],
        })).Policy;
        var policyArn = created.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        Ensure(created.PolicyName == policyName, $"expected PolicyName {Py.Repr(policyName)}, got {Py.Repr(created.PolicyName)}");
        Ensure(created.DefaultVersionId == "v1", $"expected DefaultVersionId 'v1', got {Py.Repr(created.DefaultVersionId)}");
        Ensure(policyArn.EndsWith($":policy/{policyName}", StringComparison.Ordinal), $"unexpected policy ARN shape: {Py.Repr(policyArn)}");

        var fetched = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy;
        Ensure(fetched.DefaultVersionId == "v1", $"expected DefaultVersionId 'v1' on read-back, got {Py.Repr(fetched.DefaultVersionId)}");

        var badName = FidelityContext.UniqueName("sim2real-bad-policy-");
        var (code, message) = await Error(
            () => iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = badName, PolicyDocument = "{not valid json" }),
            result => ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = result.Policy.Arn })));
        Ensure(code == "MalformedPolicyDocument", $"expected MalformedPolicyDocument, got {code}");
        Ensure(message == "Syntax errors in policy.", $"expected message 'Syntax errors in policy.', got {Py.Repr(message)}");

        var badArn = Py.RSplit(policyArn, ":policy/", 1)[0] + $":policy/{badName}";
        var (notFound, notFoundMessage) = await Error(
            () => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = badArn }),
            _ => ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = badArn })));
        Ensure(
            notFound == "NoSuchEntity",
            $"malformed CreatePolicy must not persist a policy under {Py.Repr(badName)}: expected NoSuchEntity, got {notFound}");
        var expected = $"Policy {badArn} was not found.";
        Ensure(notFoundMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(notFoundMessage)}");
    }

    /// <summary>
    /// Call fn(); return its error (code, message). An unexpected SUCCESS raises rather than returning a
    /// falsy sentinel.
    /// </summary>
    private static async Task<(string, string)> Error<T>(Func<Task<T>> fn, Action<T>? onSuccess = null)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        if (onSuccess is not null)
        {
            onSuccess(result);
        }

        throw Fail($"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
    }
}
