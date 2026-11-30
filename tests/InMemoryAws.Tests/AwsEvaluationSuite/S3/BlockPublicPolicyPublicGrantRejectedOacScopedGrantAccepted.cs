// Translated from behavioral/s3/check_block_public_policy_public_grant_rejected_oac_scoped_grant_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.block-public-policy-public-grant-rejected-oac-scoped-grant-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class BlockPublicPolicyPublicGrantRejectedOacScopedGrantAccepted
{
    /// <summary>
    /// With BlockPublicPolicy on, an anonymous-read grant is refused and leaves the stored policy
    /// unchanged, while a CloudFront grant scoped by AWS:SourceArn is accepted and reads as non-public.
    /// </summary>
    [Test]
    [DisplayName("s3.block-public-policy-public-grant-rejected-oac-scoped-grant-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // _tenant_services_bucket: versioned, SSE-S3, all four public-access blocks on, and the SSL-deny policy.
        var bucket = await S3Fidelity.HardenedBucket(ctx, "sim2real-cfmt-bpp-", b => S3Fidelity.EnforceSslPolicy(b, "DenyNonSSL"));
        var @base = S3Fidelity.EnforceSslPolicy(bucket, "DenyNonSSL");

        var @public = S3Fidelity.WithStatement(@base, new JsonObject
        {
            ["Sid"] = "AnonymousRead",
            ["Effect"] = "Allow",
            ["Principal"] = "*",
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
        });
        var callerArn = ctx.CallerArn;
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = @public.ToJsonString() }),
            "the call succeeded where real AWS rejects it");
        Ensure(code == "AccessDenied", $"a public grant under BlockPublicPolicy was refused with {Py.Repr(code)}, expected 'AccessDenied'");
        Ensure(
            message ==
                $"User: {callerArn} is not authorized to perform: s3:PutBucketPolicy on resource: " +
                $"\"arn:aws:s3:::{bucket}\" because public policies are prevented by the " +
                "BlockPublicPolicy setting in S3 Block Public Access.",
            $"the BlockPublicPolicy refusal must name the caller, the action and the setting; got {Py.Repr(message)}");
        var unchanged = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(unchanged, @base), $"the refused put changed the stored policy to {S3Fidelity.ReprJson(unchanged)}");

        // The distribution is never created: S3 does not resolve SourceArn, which only scopes the grant.
        var distributionArn = $"arn:aws:cloudfront::{ctx.Account}:distribution/EDFDVBD6EXAMPLE";
        var grant = new JsonObject
        {
            ["Sid"] = "AllowCloudFrontServicePrincipal",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "cloudfront.amazonaws.com" },
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["AWS:SourceArn"] = distributionArn } },
        };
        var @fixed = S3Fidelity.WithStatement(@base, grant);
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = @fixed.ToJsonString() });
        var stored = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(stored, @fixed), $"the OAC-scoped grant reads back as {S3Fidelity.ReprJson(stored)}");
        var isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
        Ensure(isPublic == false, $"a grant scoped to one distribution's ARN reads as {{'IsPublic': {Py.Repr(isPublic)}}}, expected non-public");
    }
}
