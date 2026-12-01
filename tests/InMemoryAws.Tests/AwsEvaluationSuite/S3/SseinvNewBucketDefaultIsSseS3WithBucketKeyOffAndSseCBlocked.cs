// Translated from behavioral/s3/check_sseinv_new_bucket_default_is_sse_s3_with_bucket_key_off_and_sse_c_blocked.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sseinv-new-bucket-default-is-sse-s3-with-bucket-key-off-and-sse-c-blocked</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseinvNewBucketDefaultIsSseS3WithBucketKeyOffAndSseCBlocked
{
    /// <summary>
    /// An unconfigured bucket reports one rule (AES256, BucketKeyEnabled false, SSE-C blocked),
    /// and its objects are AES256 with no KMS fields on PutObject or HeadObject.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/default-encryption-faq.html
    /// </summary>
    [Test]
    [DisplayName("s3.sseinv-new-bucket-default-is-sse-s3-with-bucket-key-off-and-sse-c-blocked")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3SseInv.Bucket(ctx, FidelityContext.UniqueName("sim2real-sseinv-dflt-"));

        var rule = await S3SseInv.DefaultRule(s3, bucket);
        Ensure(
            Py.Equal(rule.GetValueOrDefault("ApplyServerSideEncryptionByDefault"), new Dictionary<string, object?> { ["SSEAlgorithm"] = "AES256" }),
            $"an unconfigured bucket must default to SSE-S3 with no key id, got {Py.Repr(rule)}");
        Ensure(rule.GetValueOrDefault("BucketKeyEnabled") is false, $"BucketKeyEnabled: {Py.Repr(rule)}");
        var blocked = (rule.GetValueOrDefault("BlockedEncryptionTypes") as Dictionary<string, object?>)?.GetValueOrDefault("EncryptionType");
        Ensure(Py.Equal(blocked, new[] { "SSE-C" }), $"a new bucket blocks SSE-C by default, got {Py.Repr(blocked)}");

        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "o.txt", ContentBody = "x" });
        var head = await S3Fidelity.HeadObject(s3, bucket, "o.txt");
        foreach (var (sse, keyId, bucketKey, what) in new[]
        {
            (put.ServerSideEncryptionMethod?.Value, put.ServerSideEncryptionKeyManagementServiceKeyId, put.BucketKeyEnabled, "PutObject"),
            (head.ServerSideEncryptionMethod?.Value, head.ServerSideEncryptionKeyManagementServiceKeyId, head.BucketKeyEnabled, "HeadObject"),
        })
        {
            Ensure(sse == "AES256", $"{what} reported ServerSideEncryption={Py.Repr(sse)}");
            var leaked = new List<string>();
            if (keyId is not null)
            {
                leaked.Add("SSEKMSKeyId");
            }

            if (bucketKey is not null)
            {
                leaked.Add("BucketKeyEnabled");
            }

            Ensure(leaked.Count == 0, $"{what} on an SSE-S3 object carries KMS fields {Py.Repr(leaked)}");
        }
    }
}
