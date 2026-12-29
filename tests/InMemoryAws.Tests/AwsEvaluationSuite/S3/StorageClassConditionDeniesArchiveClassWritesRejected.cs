// Translated from behavioral/s3/check_storage_class_condition_denies_archive_class_writes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.storage-class-condition-denies-archive-class-writes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StorageClassConditionDeniesArchiveClassWritesRejected
{
    private const string Check = "storage-class-condition-denies-archive-class-writes-rejected";
    private static readonly string[] ArchiveClasses = ["GLACIER", "DEEP_ARCHIVE"];

    /// <summary>
    /// A bucket policy denying s3:PutObject for an archive s3:x-amz-storage-class refuses an upload
    /// and a copy that request GLACIER, while STANDARD_IA and a write naming no class are stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/security_iam_service-with-iam.html
    /// </summary>
    [Test]
    [DisplayName("s3.storage-class-condition-denies-archive-class-writes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-scls-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = JsonSerializer.Serialize(new
            {
                Version = "2012-10-17",
                Statement = new[]
                {
                    new
                    {
                        Sid = "NoArchiveClassWrites",
                        Effect = "Deny",
                        Principal = new { AWS = ctx.Account },
                        Action = "s3:PutObject",
                        Resource = $"arn:aws:s3:::{bucket}/*",
                        Condition = new { StringEquals = new Dictionary<string, string[]> { ["s3:x-amz-storage-class"] = ArchiveClasses } },
                    },
                },
            }),
        });
        await S3PolicyConditions.UntilDenied(
            ctx,
            async n => $"('accepted', {(await Put(s3, bucket, $"warmup/{n}", "w"u8.ToArray(), S3StorageClass.DeepArchive)).HttpStatusCode})",
            (budget, last) => $"the bucket policy never took effect in {budget:F0}s: {last}");

        const string accepted = "the request was expected to be refused but succeeded";
        var got = await S3Fidelity.ErrorPair(() => Put(s3, bucket, "archive.bin", "cold bytes"u8.ToArray(), S3StorageClass.Glacier), accepted);
        Ensure(got == S3PolicyConditions.ExplicitDeny(ctx, "s3:PutObject", bucket, "archive.bin"), $"a GLACIER upload was answered {S3Fidelity.Repr(got)}");
        var missing = await S3Fidelity.HeadError(s3, bucket, "archive.bin", accepted);
        Ensure(missing.Code == "404", $"the refused upload left an object behind: {missing}");

        await Put(s3, bucket, "archive.bin", "warm bytes"u8.ToArray(), S3StorageClass.StandardInfrequentAccess);
        var head = await s3.GetObjectMetadataAsync(bucket, "archive.bin");
        Ensure(head.StorageClass?.Value == "STANDARD_IA", $"the STANDARD_IA neighbour was stored as {Py.Repr(head.StorageClass?.Value)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, "archive.bin");
        Ensure(body.AsSpan().SequenceEqual("warm bytes"u8), $"the allowed upload reads back as {Py.Repr(body)}");

        await Put(s3, bucket, "plain.bin", "default class"u8.ToArray());
        var plain = await s3.GetObjectMetadataAsync(bucket, "plain.bin");
        Ensure(plain.StorageClass is null, $"a write naming no class should be STANDARD, reported as {Py.Repr(plain.StorageClass?.Value)}");

        got = await S3Fidelity.ErrorPair(
            () => s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = "archive.bin",
                DestinationBucket = bucket,
                DestinationKey = "archive-copy.bin",
                StorageClass = S3StorageClass.Glacier,
            }),
            accepted);
        Ensure(
            got == S3PolicyConditions.ExplicitDeny(ctx, "s3:PutObject", bucket, "archive-copy.bin"),
            $"a copy into GLACIER was answered {S3Fidelity.Repr(got)}");
        missing = await S3Fidelity.HeadError(s3, bucket, "archive-copy.bin", accepted);
        Ensure(missing.Code == "404", $"the refused copy left an object behind: {missing}");
    }

    private static Task<PutObjectResponse> Put(AmazonS3Client s3, string bucket, string key, byte[] body, S3StorageClass? storageClass = null) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), StorageClass = storageClass });
}
