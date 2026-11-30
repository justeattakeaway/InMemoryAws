// Translated from behavioral/s3/check_s3_tls_deny_policy_naming_another_buckets_arn_rejected_malformed_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-tls-deny-policy-naming-another-buckets-arn-rejected-malformed-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TlsDenyPolicyNamingAnotherBucketsArnRejectedMalformedPolicy
{
    private const string Check = "s3-tls-deny-policy-naming-another-buckets-arn-rejected-malformed-policy";

    /// <summary>
    /// An enforce-TLS policy whose Resource names a different bucket is refused MalformedPolicy and
    /// the stored policy is unchanged; the identical statement naming this bucket is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-tls-deny-policy-naming-another-buckets-arn-rejected-malformed-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-polres-", Check, tagKey: "sim2real-check");
        var own = EnforceSslPolicy(bucket, "DenyNonTls");
        await PutPolicy(s3, bucket, own);
        var before = await StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(before, own), $"the TLS-deny policy must read back as written; got {ReprJson(before)}");

        var foreign = EnforceSslPolicy($"{bucket}-old", "DenyNonTls");
        var got = await ErrorPair(() => PutPolicy(s3, bucket, foreign), "the call succeeded where real AWS rejects it; it returned {}");
        Ensure(
            got == ("MalformedPolicy", "Policy has invalid resource"),
            $"a policy whose resources belong to another bucket must be refused MalformedPolicy; got {Repr(got)}");
        var after = await StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(after, own), $"the refused put must leave the stored policy unchanged; got {ReprJson(after)}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var gone = await RawError(ctx, "GET", $"{bucket}?policy", "the call succeeded where real AWS rejects it; it returned {}");
        Ensure(gone.Code == "NoSuchBucketPolicy", $"a deleted policy must read back not-found; got {Repr((gone.Code, gone.Message))}");

        await PutPolicy(s3, bucket, own);
        var restored = await StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(restored, own), $"the identical own-bucket put must be accepted again; got {ReprJson(restored)}");
    }

    private static Task PutPolicy(Amazon.S3.IAmazonS3 s3, string bucket, JsonObject policy) =>
        s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
}
