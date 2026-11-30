// Translated from behavioral/s3/check_s3_bucket_policy_with_an_unknown_s3_condition_key_rejected_malformed_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-bucket-policy-with-an-unknown-s3-condition-key-rejected-malformed-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3BucketPolicyWithAnUnknownS3ConditionKeyRejectedMalformedPolicy
{
    private const string Check = "s3-bucket-policy-with-an-unknown-s3-condition-key-rejected-malformed-policy";

    /// <summary>
    /// A bucket policy whose condition names an s3: key that does not exist is refused MalformedPolicy and
    /// leaves the stored policy untouched; the same statement with the real key is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-bucket-policy-with-an-unknown-s3-condition-key-rejected-malformed-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-polkey-", Check, tagKey: "sim2real-check");
        var @base = S3Fidelity.EnforceSslPolicy(bucket, "DenyNonTls");
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = @base.ToJsonString() });
        var before = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(before, @base), $"the TLS-deny policy must read back as written; got {S3Fidelity.ReprJson(before)}");

        var typo = WithSseDeny(@base, bucket, "s3:x-amz-server-side-encryption-algorithm");
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = typo.ToJsonString() }),
            "the call succeeded where real AWS rejects it");
        Ensure(
            got == ("MalformedPolicy", "Policy has an invalid condition key"),
            $"a condition on an s3: key that does not exist must be refused MalformedPolicy; got {S3Fidelity.Repr(got)}");
        var after = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(after, @base), $"the refused put must leave the stored policy unchanged; got {S3Fidelity.ReprJson(after)}");

        var @fixed = WithSseDeny(@base, bucket, "s3:x-amz-server-side-encryption");
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = @fixed.ToJsonString() });
        var stored = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(stored, @fixed), $"the statement with the real condition key must be stored; got {S3Fidelity.ReprJson(stored)}");
    }

    /// <summary><c>_with_sse_deny(base, bucket, key)</c>: base plus a statement denying PutObject unless condition key <paramref name="key"/> equals AES256.</summary>
    private static JsonObject WithSseDeny(JsonObject @base, string bucket, string key) =>
        S3Fidelity.WithStatement(@base, new JsonObject
        {
            ["Sid"] = "DenyUnencryptedPut",
            ["Effect"] = "Deny",
            ["Principal"] = new JsonObject { ["AWS"] = "*" },
            ["Action"] = "s3:PutObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
            ["Condition"] = new JsonObject { ["StringNotEquals"] = new JsonObject { [key] = "AES256" } },
        });
}
