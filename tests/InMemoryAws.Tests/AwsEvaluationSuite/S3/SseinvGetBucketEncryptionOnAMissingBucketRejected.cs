// Translated from behavioral/s3/check_sseinv_get_bucket_encryption_on_a_missing_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sseinv-get-bucket-encryption-on-a-missing-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseinvGetBucketEncryptionOnAMissingBucketRejected
{
    private const string Missing = "The specified bucket does not exist";

    /// <summary>
    /// GetBucketEncryption on a bucket just deleted is NoSuchBucket naming it, never the AES256
    /// default rule it answered with moments before the delete.
    /// </summary>
    /// <remarks>
    /// The refusal is read off the wire: the .NET SDK drops the error document's <c>BucketName</c>.
    /// </remarks>
    [Test]
    [DisplayName("s3.sseinv-get-bucket-encryption-on-a-missing-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-sseinv-nx-");

        var rule = await S3SseInv.DefaultRule(s3, bucket); // positive control
        var algorithm = (rule.GetValueOrDefault("ApplyServerSideEncryptionByDefault") as Dictionary<string, object?>)?.GetValueOrDefault("SSEAlgorithm");
        Ensure(algorithm as string == "AES256", Py.Repr(rule));

        await s3.DeleteBucketAsync(bucket);

        var (_, code, message) = await S3Fidelity.Raw(ctx, "GET", $"{bucket}?encryption");
        var bucketName = await S3CoreFidelity.RawErrorDetail(ctx, HttpMethod.Get, $"{bucket}?encryption", null, "BucketName");
        var got = (code, message, bucketName);
        Ensure(
            got == ("NoSuchBucket", Missing, bucket),
            $"GetBucketEncryption on the deleted bucket must be NoSuchBucket with {Py.Repr(Missing)} naming the bucket, not the AES256 default it answered with before the delete; got {Py.Repr(got)}");
    }
}
