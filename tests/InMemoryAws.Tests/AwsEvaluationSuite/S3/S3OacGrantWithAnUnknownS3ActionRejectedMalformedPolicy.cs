// Translated from behavioral/s3/check_s3_oac_grant_with_an_unknown_s3_action_rejected_malformed_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oac-grant-with-an-unknown-s3-action-rejected-malformed-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OacGrantWithAnUnknownS3ActionRejectedMalformedPolicy
{
    private const string Check = "s3-oac-grant-with-an-unknown-s3-action-rejected-malformed-policy";

    /// <summary>
    /// A CloudFront origin-access grant naming an action S3 does not define is refused MalformedPolicy and
    /// leaves the TLS-deny policy in place; the same grant with s3:GetObject is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oac-grant-with-an-unknown-s3-action-rejected-malformed-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-polact-", Check, tagKey: "sim2real-check");
        var @base = S3Fidelity.EnforceSslPolicy(bucket, "DenyNonTls");
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = @base.ToJsonString() });
        var before = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(before, @base), $"the TLS-deny policy must read back as written; got {S3Fidelity.ReprJson(before)}");

        var typo = WithOacGrant(ctx, @base, bucket, "s3:GetObjects");
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = typo.ToJsonString() }),
            "the call succeeded where real AWS rejects it");
        Ensure(
            got == ("MalformedPolicy", "Policy has invalid action"),
            $"a grant of an action S3 does not define must be refused MalformedPolicy; got {S3Fidelity.Repr(got)}");
        var after = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(after, @base), $"the refused put must leave the TLS-deny policy unchanged; got {S3Fidelity.ReprJson(after)}");

        var @fixed = WithOacGrant(ctx, @base, bucket, "s3:GetObject");
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = @fixed.ToJsonString() });
        var stored = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(stored, @fixed), $"the corrected grant must be stored as written; got {S3Fidelity.ReprJson(stored)}");
    }

    /// <summary><c>_with_oac_grant(ctx, base, bucket, action)</c>: base plus a CloudFront service-principal grant of <paramref name="action"/>.</summary>
    private static JsonObject WithOacGrant(FidelityContext ctx, JsonObject @base, string bucket, string action)
    {
        // The distribution is never created: S3 does not resolve SourceArn, which only scopes the grant.
        var distribution = $"arn:aws:cloudfront::{ctx.Account}:distribution/EDFDVBD6EXAMPLE";
        return S3Fidelity.WithStatement(@base, new JsonObject
        {
            ["Sid"] = "AllowCloudFrontServicePrincipal",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "cloudfront.amazonaws.com" },
            ["Action"] = action,
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["AWS:SourceArn"] = distribution } },
        });
    }
}
