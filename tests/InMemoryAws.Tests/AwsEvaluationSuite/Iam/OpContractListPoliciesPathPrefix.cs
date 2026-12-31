// Translated from behavioral/iam/check_op_contract_list_policies_path_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listPolicies-path-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListPoliciesPathPrefix
{
    private const string Check = "op-contract-listPolicies-path-prefix";

    private static readonly string PolicyDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:DeleteBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// PathPrefix + Scope=Local returns exactly the customer managed policy the check created; an invalid
    /// Scope value is rejected by the service with the exact ValidationError message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listPolicies-path-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var suffix = FidelityContext.UniqueName("sim2real-batch09-pol");
        var path = $"/{suffix}/";
        var policyName = $"{suffix}-policy";
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = PolicyDoc,
            Path = path,
            Tags = [new Tag { Key = "sim2real-check", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        var resp = await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Local", PathPrefix = path });
        var policies = (resp.Policies ?? []);
        Ensure(policies.Count == 1, $"expected exactly 1 policy under {path}, got {Py.Repr(policies)}");
        Ensure(policies[0].PolicyName == policyName, $"expected PolicyName {policyName}, got {policies[0].PolicyName}");
        Ensure(policies[0].Arn == policyArn, $"expected Arn {policyArn}, got {policies[0].Arn}");
        Ensure(policies[0].AttachmentCount == 0, $"expected AttachmentCount 0, got {policies[0].AttachmentCount!.Value}");

        // Error boundary: Scope has a closed enum (All/AWS/Local) but botocore does not validate enum
        // members client-side, so an invalid value is sent over the wire and rejected by IAM itself.
        AmazonServiceException error = default!;
        try
        {
            await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Bogus" });
            throw Fail("expected ValidationError for Scope=Bogus");
        }
        catch (AmazonServiceException exc)
        {
            error = exc;
        }

        Ensure(error.ErrorCode == "ValidationError", $"expected ValidationError, got {error.ErrorCode}");
        var expected = "1 validation error detected: Value at 'scope' failed to satisfy constraint: Member must satisfy enum value set: [All, Local, AWS]";
        Ensure(error.Message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(error.Message)}");
    }
}
