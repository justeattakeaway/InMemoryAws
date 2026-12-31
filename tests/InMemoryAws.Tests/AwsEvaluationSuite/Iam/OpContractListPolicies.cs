// Translated from behavioral/iam/check_op_contract_list_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListPolicies
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedPathPrefix = "badpath";

    private const string Check = "op-contract-list-policies";

    private const string PathPrefixMessage = "The specified value for pathPrefix is invalid. It must begin with the / character and contain only alphanumeric characters and/or / characters.";

    /// <summary>
    /// ListPolicies(Scope=Local) surfaces a freshly created customer-managed policy; malformed PathPrefix
    /// -&gt; ValidationError.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var policyName = FidelityContext.UniqueName("sim2real-behav-policy-");
        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
        };
        var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(policyDoc),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = created.Arn }));

        var policies = await ListAll(iam);
        ManagedPolicy? match = (policies.Where(p => p.PolicyName == policyName)).FirstOrDefault();
        Ensure(match is not null, $"{policyName} not found in ListPolicies(Scope=Local) output");
        Ensure(match!.Arn == created.Arn, $"listed Arn {Py.Repr(match!.Arn)} != created Arn {Py.Repr(created.Arn)}");
        Ensure(match!.PolicyId == created.PolicyId, $"listed PolicyId {Py.Repr(match!.PolicyId)} != created PolicyId {Py.Repr(created.PolicyId)}");
        Ensure(match!.IsAttachable!.Value == true, $"expected IsAttachable True, got {Py.Repr(match!.IsAttachable)}");
        Ensure(
            match!.DefaultVersionId == created.DefaultVersionId,
            $"listed DefaultVersionId {Py.Repr(match!.DefaultVersionId)} != created DefaultVersionId {Py.Repr(created.DefaultVersionId)}");

        var (code, message) = await Error(() => iam.ListPoliciesAsync(new ListPoliciesRequest { PathPrefix = RefusedPathPrefix }));
        Ensure(code == "ValidationError", $"expected ValidationError, got {Py.Repr(code)}");
        Ensure(message == PathPrefixMessage, $"expected message {Py.Repr(PathPrefixMessage)}, got {Py.Repr(message)}");
    }

    private static async Task<List<ManagedPolicy>> ListAll(AmazonIdentityManagementServiceClient iam)
    {
        List<ManagedPolicy> items = [];
        string? marker = null;

        while (true)
        {
            var resp = !string.IsNullOrEmpty(marker) ? await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Local", Marker = marker }) : await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Local" });
            items.AddRange((resp.Policies ?? []));

            if (resp.IsTruncated != true)
            {
                break;
            }

            marker = resp.Marker;
        }

        return items;
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
