// Translated from behavioral/s3/check_s3_csv_sse_kms_object_reports_one_aws_managed_key_and_no_bucket_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-sse-kms-object-reports-one-aws-managed-key-and-no-bucket-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvSseKmsObjectReportsOneAwsManagedKeyAndNoBucketKey
{
    private const string Check = "s3-csv-sse-kms-object-reports-one-aws-managed-key-and-no-bucket-key";

    /// <summary>
    /// An object written under a key-less aws:kms default reports one AWS managed key ARN (this
    /// account and region, key/ not alias/) on put, head and get, and no BucketKeyEnabled.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-sse-kms-object-reports-one-aws-managed-key-and-no-bucket-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-kms-", tags: S3CsvEstate.CheckTag(Check));
        var put = await S3CsvEstate.Seed(s3, bucket);
        var head = await s3.GetObjectMetadataAsync(bucket, S3CsvEstate.Key);
        using var get = await s3.GetObjectAsync(bucket, S3CsvEstate.Key);
        await S3Fidelity.ReadBody(get);
        var keys = new Dictionary<string, (string?, string?)>
        {
            ["put"] = (put.ServerSideEncryptionMethod?.Value, put.ServerSideEncryptionKeyManagementServiceKeyId),
            ["head"] = (head.ServerSideEncryptionMethod?.Value, head.ServerSideEncryptionKeyManagementServiceKeyId),
            ["get"] = (get.ServerSideEncryptionMethod?.Value, get.ServerSideEncryptionKeyManagementServiceKeyId),
        };
        Ensure(keys.Values.Distinct().Count() == 1, $"put, head and get must agree on the key; got {Py.Repr(keys)}");
        var (sse, keyArn) = keys["head"];
        Ensure(sse == "aws:kms", $"the object must be SSE-KMS; got {Py.Repr(sse)}");
        var prefix = $"arn:aws:kms:{ctx.Region}:{ctx.Account}:key/";
        Ensure(
            !string.IsNullOrEmpty(keyArn) && keyArn.StartsWith(prefix, StringComparison.Ordinal) && keyArn.Length > prefix.Length,
            $"SSEKMSKeyId must be a key ARN in this account and region; got {Py.Repr(keyArn)}");
        // The .NET SDK reports an absent BucketKeyEnabled as false; botocore leaves the key out, so the
        // header itself is read.
        var rawHead = await S3Fidelity.RawObject(ctx, HttpMethod.Head, bucket, S3CsvEstate.Key);
        var rawGet = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, S3CsvEstate.Key);
        const string bucketKeyHeader = "x-amz-server-side-encryption-bucket-key-enabled";
        Ensure(
            rawHead.Header(bucketKeyHeader) is null && rawGet.Header(bucketKeyHeader) is null,
            $"BucketKeyEnabled must be absent when it was never enabled; head {Py.Repr(rawHead.Header(bucketKeyHeader))}");
    }
}
