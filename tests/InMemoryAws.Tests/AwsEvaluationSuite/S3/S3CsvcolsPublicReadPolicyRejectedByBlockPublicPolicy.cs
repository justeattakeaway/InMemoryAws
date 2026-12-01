// Translated from behavioral/s3/check_s3_csvcols_public_read_policy_rejected_by_block_public_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-public-read-policy-rejected-by-block-public-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsPublicReadPolicyRejectedByBlockPublicPolicy
{
    /// <summary>
    /// Under BlockPublicPolicy, a policy granting public s3:GetObject is rejected with S3's exact
    /// AccessDenied message naming the setting, and the bucket's existing SSL-enforcement policy is left
    /// in place, unchanged by the refused write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-public-read-policy-rejected-by-block-public-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.HardenedBucket(
            ctx, "sim2real-scn-csvcols-", b => S3Fidelity.EnforceSslPolicy(b), tag: "s3-csvcols-public-read-policy-rejected-by-block-public-policy");

        var before = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(before?["Statement"]?[0]?["Effect"]?.GetValue<string>() == "Deny", $"positive control: the SSL policy is in place; got {S3Fidelity.ReprJson(before)}");
        var @public = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = "*",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/*",
            }),
        };
        var callerArn = ctx.CallerArn;
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = @public.ToJsonString() }),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(code == "AccessDenied", $"BlockPublicPolicy must refuse a public policy with AccessDenied; got {Py.Repr(code)}");
        Ensure(
            message ==
                $"User: {callerArn} is not authorized to perform: s3:PutBucketPolicy on resource: " +
                $"\"arn:aws:s3:::{bucket}\" because public policies are prevented by the " +
                "BlockPublicPolicy setting in S3 Block Public Access.",
            $"the BlockPublicPolicy refusal must name the caller, the action and the setting; got {Py.Repr(message)}");
        var after = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(after, before), $"the refused write must leave the SSL policy unchanged; got {S3Fidelity.ReprJson(after)}");
    }
}
