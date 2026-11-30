// Translated from behavioral/s3/check_put_object_lock_retention_without_an_integrity_checksum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-lock-retention-without-an-integrity-checksum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectLockRetentionWithoutAnIntegrityChecksumRejected
{
    private const string Check = "put-object-lock-retention-without-an-integrity-checksum-rejected";

    private static readonly (string?, string?) Expected = (
        "InvalidRequest",
        "Content-MD5 OR x-amz-checksum- HTTP header is required for Put Object requests with Object Lock parameters");

    /// <summary>
    /// An upload that sets an Object Lock retention without Content-MD5 or a checksum is refused
    /// and stores nothing; the identical upload with a CRC32 checksum is stored and locked.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-lock-retention-without-an-integrity-checksum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // Only send a checksum when the operation demands one, so the upload goes out without any.
        var bare = ctx.S3Client(requestChecksumCalculation: RequestChecksumCalculation.WHEN_REQUIRED);
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-locksum-");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        var until = S3Fidelity.WholeSeconds(FidelityTime.UtcNow.UtcDateTime.AddDays(1));
        const string key = "retained.bin";
        var body = Encoding.UTF8.GetBytes("retained bytes");

        // ChecksumAlgorithm="CRC32" makes botocore compute and send the CRC32 even under when_required;
        // the .NET SDK then sends only x-amz-sdk-checksum-algorithm, so the port passes the value itself.
        PutObjectRequest Locked(bool crc32 = false) => new()
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = until,
            ChecksumAlgorithm = crc32 ? ChecksumAlgorithm.CRC32 : null,
            ChecksumCRC32 = crc32 ? S3Fidelity.Crc32B64(body) : null,
        };

        var got = await S3Fidelity.ClientError(() => bare.PutObjectAsync(Locked()), "expected a refusal, but the upload was stored");
        Ensure(got == Expected, $"a locked upload with no checksum gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Expected)}");
        var left = await KeyVersions(s3, bucket, key);
        Ensure(left.Count == 0, $"the refused upload left {left.Count} version(s) under its key");

        var put = await bare.PutObjectAsync(Locked(crc32: true));
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = put.VersionId });
        Ensure(head.ObjectLockMode?.Value == "GOVERNANCE", $"the checksummed upload carries lock mode {Py.Repr(head.ObjectLockMode?.Value)}");
        var retained = S3Fidelity.Utc(head.ObjectLockRetainUntilDate);
        Ensure(
            retained == until,
            $"the checksummed upload is retained until {Stamp(retained)}, expected {Stamp(until)}");
        var stored = await KeyVersions(s3, bucket, key);
        Ensure(stored.SequenceEqual([put.VersionId]), $"the key holds {stored.Count} version(s), expected 1");
    }

    /// <summary><c>_key_versions(s3, bucket, key)</c>: version ids of every version and delete marker stored under exactly <paramref name="key"/>.</summary>
    private static async Task<List<string>> KeyVersions(IAmazonS3 s3, string bucket, string key)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        return [.. (listing.Versions ?? []).Where(v => v.Key == key).Select(v => v.VersionId)];
    }

    private static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
