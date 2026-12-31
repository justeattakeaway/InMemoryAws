// Translated from behavioral/iam/check_op_contract_list_policy_versions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-policy-versions</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListPolicyVersions
{
    private const string Check = "op-contract-list-policy-versions";

    /// <summary>
    /// ListPolicyVersions reports both the default v1 and a newly added non-default v2; bogus PolicyArn
    /// -&gt; NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-policy-versions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var policyName = FidelityContext.UniqueName("sim2real-behav-policy-");
        JsonNode? docV1 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
        };
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(docV1),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        JsonNode? docV2 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        };
        var v2 = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Dumps(docV2),
            SetAsDefault = false,
        })).PolicyVersion;
        ctx.OnCleanup(() => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v2.VersionId }));

        var versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        Ensure(versions.Count == 2, $"expected 2 versions, got {versions.Count}: {Py.Repr(versions)}");
        var defaultVersions = versions.Where(v => v.IsDefaultVersion == true).Select(v => v.VersionId).ToList();
        var nonDefaultVersions = versions.Where(v => v.IsDefaultVersion != true).Select(v => v.VersionId).ToList();
        Ensure(defaultVersions.SequenceEqual(["v1"]), $"expected default version ['v1'], got {Py.Repr(defaultVersions)}");
        Ensure(
            nonDefaultVersions.SequenceEqual([v2.VersionId]),
            $"expected non-default version [{Py.Repr(v2.VersionId)}], got {Py.Repr(nonDefaultVersions)}");

        var bogusArn = $"arn:aws:iam::{accountId}:policy/{FidelityContext.UniqueName("sim2real-nope-")}";
        var (code, message) = await Error(() => iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = bogusArn }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"Policy {bogusArn} does not exist or is not attachable.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
