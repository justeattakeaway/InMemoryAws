// Translated from behavioral/s3/check_s3_csv_sse_kms_etag_is_not_the_body_md5_while_sse_s3_etag_is.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-sse-kms-etag-is-not-the-body-md5-while-sse-s3-etag-is</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvSseKmsEtagIsNotTheBodyMd5WhileSseS3EtagIs
{
    private const string Check = "s3-csv-sse-kms-etag-is-not-the-body-md5-while-sse-s3-etag-is";

    /// <summary>
    /// The same CSV gets its MD5 as ETag under SSE-S3, but under SSE-KMS neither of two PUTs of
    /// identical bytes yields the MD5 as its ETag.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-sse-kms-etag-is-not-the-body-md5-while-sse-s3-etag-is")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var md5 = S3Fidelity.Md5Hex(S3CsvEstate.Csv);
        var plain = await S3CsvEstate.Bucket(ctx, "sim2real-csv-et3-", kms: false, versioned: false, tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, plain);
        var ePlain = await s3.GetObjectMetadataAsync(plain, S3CsvEstate.Key);
        Ensure(
            ePlain.ServerSideEncryptionMethod?.Value == "AES256",
            $"the control bucket must default to SSE-S3; got {Py.Repr(ePlain.ServerSideEncryptionMethod?.Value)}");
        Ensure(ePlain.ETag.Trim('"') == md5, $"under SSE-S3 a single-part ETag is the body MD5 {md5}; got {Py.Repr(ePlain.ETag)}");
        var kms = await S3CsvEstate.Bucket(ctx, "sim2real-csv-etk-", versioned: false, tags: S3CsvEstate.CheckTag(Check));
        var first = (await S3CsvEstate.Seed(s3, kms, key: "a.csv")).ETag.Trim('"');
        var second = (await S3CsvEstate.Seed(s3, kms, key: "b.csv")).ETag.Trim('"');
        Ensure(
            first != md5 && second != md5,
            $"under SSE-KMS the ETag must not be the body MD5 {md5}; got {Py.Repr(first)}, {Py.Repr(second)}");
    }
}
