// Translated from behavioral/iam/check_op_contract_get_policy_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-getPolicyVersion</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractGetPolicyVersion
{
    private const string Check = "op-contract-getPolicyVersion";

    private static readonly JsonNode? PolicyDocValue = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
    };

    /// <summary>
    /// GetPolicyVersion returns the submitted document exactly as the default v1; a never-created v2, and
    /// v1 once the policy is deleted, fail with NoSuchEntity and the exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-getPolicyVersion")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-getpv-");
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(PolicyDocValue),
            Tags = [new Tag { Key = "sim2real-check", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => DeleteIfPresent(iam, arn));

        var version = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v1" })).PolicyVersion;
        Ensure(version.IsDefaultVersion!.Value == true, $"expected v1 to be the default version, got {Py.Repr(version)}");
        var doc = PolicyDoc(Document(version.Document)?.DeepClone());
        Ensure(Py.Equal(doc, PolicyDocValue), $"expected {Py.Repr(PolicyDocValue)} byte-for-byte, got {Py.Repr(doc)}");

        var (code, message) = await Error(() => iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v2" }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for nonexistent version, got {code}");
        var expected = $"Policy {arn} version v2 does not exist or is not attachable.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        var (codeAfterDelete, messageAfterDelete) = await Error(() => iam.GetPolicyVersionAsync(new GetPolicyVersionRequest
        {
            PolicyArn = arn,
            VersionId = "v1",
        }));
        Ensure(codeAfterDelete == "NoSuchEntity", $"expected NoSuchEntity for v1 of a deleted policy, got {codeAfterDelete}");
        var expectedAfterDelete = $"Policy {arn} version v1 does not exist or is not attachable.";
        Ensure(messageAfterDelete == expectedAfterDelete, $"expected message {Py.Repr(expectedAfterDelete)}, got {Py.Repr(messageAfterDelete)}");
    }

    private static async Task DeleteIfPresent(AmazonIdentityManagementServiceClient iam, string arn)
    {
        try
        {
            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static JsonNode? PolicyDoc(JsonNode? doc)
    {
        if (doc is JsonObject)
        {
            return doc;
        }

        return JsonNode.Parse(Uri.UnescapeDataString(doc!.GetValue<string>()));
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
