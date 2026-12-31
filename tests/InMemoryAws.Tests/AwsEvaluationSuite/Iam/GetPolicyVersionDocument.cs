// Translated from behavioral/iam/check_get_policy_version_document.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-policy-version-document</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPolicyVersionDocument
{
    private static readonly JsonNode? MinimalPolicyDocument = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetUser",
            ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
        }),
    };

    /// <summary>
    /// GetPolicyVersion on the default version (v1) returns the exact document submitted at CreatePolicy,
    /// byte-for-byte as JSON, and marks it IsDefaultVersion=True.
    /// </summary>
    [Test]
    [DisplayName("iam.get-policy-version-document")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = Dumps(MinimalPolicyDocument),
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        var resp = await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v1" });
        var version = resp.PolicyVersion;
        JsonNode? doc = Document(version.Document);
        // Document may be URL-encoded or a dict depending on boto3/emulator
        if (Py.IsString(doc))
        {
            doc = JsonNode.Parse(Uri.UnescapeDataString(doc!.GetValue<string>()));
        }

        Ensure(Py.Equal(doc, MinimalPolicyDocument), $"expected document {Py.Repr(MinimalPolicyDocument)}, got {Py.Repr(doc)}");
        Ensure(version.VersionId == "v1", $"expected VersionId 'v1', got {Py.Repr(version.VersionId)}");
        Ensure(version.IsDefaultVersion!.Value == true, $"expected IsDefaultVersion True, got {Py.Repr(version.IsDefaultVersion)}");
    }
}
