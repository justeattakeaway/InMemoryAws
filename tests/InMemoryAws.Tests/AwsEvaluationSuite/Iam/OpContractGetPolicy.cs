// Translated from behavioral/iam/check_op_contract_get_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-getPolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractGetPolicy
{
    private static readonly string PolicyDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
    });

    /// <summary>
    /// GetPolicy returns a new policy's name, Arn, DefaultVersionId v1 and AttachmentCount 0; a
    /// never-created PolicyArn, and the policy once deleted, fail with NoSuchEntity and the exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-getPolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var policyName = FidelityContext.UniqueName("sim2real-getpolicy-");
        var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = PolicyDoc,
            Tags = [new IamTag { Key = "sim2real", Value = "op-contract-get-policy" }],
        })).Policy;
        var arn = created.Arn;
        ctx.OnCleanup(() => DeleteIfPresent(iam, arn));

        var got = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        Ensure(got.PolicyName == policyName, $"expected PolicyName {Py.Repr(policyName)}, got {Py.Repr(got.PolicyName)}");
        Ensure(got.DefaultVersionId == "v1", $"expected DefaultVersionId v1, got {Py.Repr(got.DefaultVersionId)}");
        Ensure(got.AttachmentCount == 0, $"expected AttachmentCount 0, got {Py.Repr(got.AttachmentCount)}");
        Ensure(got.Arn == arn, $"expected Arn {Py.Repr(arn)}, got {Py.Repr(got.Arn)}");

        var bogusArn = $"arn:aws:iam::{accountId}:policy/{FidelityContext.UniqueName("sim2real-getpolicy-never-")}";
        var (code, message) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = bogusArn }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a never-created policy, got {code}");
        var expected = $"Policy {bogusArn} was not found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        var (codeAfterDelete, messageAfterDelete) = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn }));
        Ensure(codeAfterDelete == "NoSuchEntity", $"expected NoSuchEntity for a deleted policy, got {codeAfterDelete}");
        var expectedAfterDelete = $"Policy {arn} was not found.";
        Ensure(messageAfterDelete == expectedAfterDelete, $"expected message {Py.Repr(expectedAfterDelete)}, got {Py.Repr(messageAfterDelete)}");
    }

    private static async Task DeleteIfPresent(AmazonIdentityManagementServiceClient iam, string arn)
    {
        try
        {
            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        }
        catch (AmazonServiceException err)
        {
            if (err.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
