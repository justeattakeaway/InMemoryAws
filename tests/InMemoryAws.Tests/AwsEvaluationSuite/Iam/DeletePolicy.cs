// Translated from behavioral/iam/check_delete_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletePolicy
{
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
    /// DeletePolicy removes the policy: GetPolicy then raises NoSuchEntity, a mutation on the dead ARN
    /// (CreatePolicyVersion) also raises NoSuchEntity, and the freed policy name is reusable by
    /// CreatePolicy with the identical ARN.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-behav-pol-");
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => DeleteToleratingNotFound(iam, arn));
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        var expected = $"Policy {arn} was not found.";

        var (getCode, getMessage) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn }));
        Ensure(getCode == ErrNoSuchEntity, $"GetPolicy after delete: expected {ErrNoSuchEntity}, got {getCode}");
        Ensure(getMessage == expected, $"GetPolicy after delete: expected message {Py.Repr(expected)}, got {Py.Repr(getMessage)}");

        var (versionCode, versionMessage) = await Error(() => iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = MinimalPolicyDocument,
            SetAsDefault = true,
        }));
        Ensure(versionCode == ErrNoSuchEntity, $"CreatePolicyVersion on a deleted policy: expected {ErrNoSuchEntity}, got {versionCode}");
        var expectedVersion = $"Policy {arn} does not exist or is not attachable.";
        Ensure(
            versionMessage == expectedVersion,
            $"CreatePolicyVersion on a deleted policy: expected message {Py.Repr(expectedVersion)}, got {Py.Repr(versionMessage)}");

        var reusedArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => DeleteToleratingNotFound(iam, reusedArn));
        Ensure(reusedArn == arn, $"freed policy name should be reusable with the identical ARN, got {reusedArn} vs {arn}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// Cleanup: delete the policy, accepting that the body already deleted it.
    /// </summary>
    private static async Task DeleteToleratingNotFound(AmazonIdentityManagementServiceClient iam, string arn)
    {
        try
        {
            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != ErrNoSuchEntity)
            {
                throw;
            }
        }
    }
}
