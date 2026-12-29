// Translated from behavioral/s3/check_put_object_without_a_checksum_into_a_default_retention_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-without-a-checksum-into-a-default-retention-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectWithoutAChecksumIntoADefaultRetentionBucketRejected
{
    private static readonly (string?, string?) NeedsIntegrity = (
        "InvalidRequest",
        "Content-MD5 OR x-amz-checksum- HTTP header is required for Put Object requests with Object Lock parameters");

    /// <summary>
    /// A plain upload into a bucket whose default Object Lock retention applies to it is refused
    /// without Content-MD5 or a checksum and stores nothing; with Content-MD5 it is stored and retained.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-without-a-checksum-into-a-default-retention-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // Only send a checksum when the operation itself requires one.
        var bare = ctx.S3Client(requestChecksumCalculation: RequestChecksumCalculation.WHEN_REQUIRED);
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-dret");
        await S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", days: 1);
        var rule = await AwaitDefaultRule(ctx, bucket);
        Ensure(
            Py.Equal(rule, new Dictionary<string, object?> { ["Mode"] = "GOVERNANCE", ["Days"] = 1 }),
            $"the bucket's default retention reads {Py.Repr(rule)}");

        const string key = "ledger/entry.json";
        var data = "{\"entry\": 1}"u8.ToArray();
        var got = await S3Fidelity.ErrorPair(() => bare.PutObjectAsync(Upload(bucket, key, data)), "the upload was expected to be refused and succeeded");
        Ensure(got == NeedsIntegrity, $"an upload with no checksum gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NeedsIntegrity)}");
        var left = await VersionIds(s3, bucket, key);
        Ensure(left.Count == 0, $"the refused upload left {left.Count} version(s) under its key");

        // Control: Object Lock enabled with no default retention accepts the same bare upload.
        var plain = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-nret");
        var conf = await S3LockConfiguration.Read(ctx, plain);
        Ensure(
            Py.Equal(conf, S3LockConfiguration.Dict()),
            $"the bucket with no default retention reads its lock configuration as {Py.Repr(conf)}");
        var looseId = (await bare.PutObjectAsync(Upload(plain, key, data))).VersionId;
        Ensure(
            looseId is not (null or "" or "null"),
            $"the bare upload with no default retention returned a version id of {looseId?.Length ?? 0} chars");
        var looseHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = plain, Key = key, VersionId = looseId });
        Ensure(looseHead.ObjectLockMode is null, $"with no default retention the upload is locked {Py.Repr(looseHead.ObjectLockMode?.Value)}");
        var looseIds = await VersionIds(s3, plain, key);
        Ensure(looseIds.SequenceEqual([looseId]), $"the bucket with no default retention holds {looseIds.Count} version(s), expected 1");

        var md5 = Convert.ToBase64String(S3Fidelity.Md5(data));
        var put = Upload(bucket, key, data);
        put.MD5Digest = md5;
        var version = (await bare.PutObjectAsync(put)).VersionId;
        Ensure(version is not (null or "" or "null"), $"the upload with Content-MD5 returned a version id of {version?.Length ?? 0} chars");
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = version });
        Ensure(head.ObjectLockMode?.Value == "GOVERNANCE", $"the upload with Content-MD5 carries lock mode {Py.Repr(head.ObjectLockMode?.Value)}");
        Ensure(head.ObjectLockRetainUntilDate is not null, "the upload with Content-MD5 has no retain-until date");
        var held = S3Fidelity.Utc(head.ObjectLockRetainUntilDate) - S3Fidelity.Utc(head.LastModified);
        Ensure(
            held >= TimeSpan.FromHours(23) && held <= TimeSpan.FromHours(25),
            $"the default 1-day retention holds the object for {held}, not about one day");
        var stored = await VersionIds(s3, bucket, key);
        Ensure(stored.SequenceEqual([version]), $"the key holds {stored.Count} version(s), expected 1");
    }

    private static PutObjectRequest Upload(string bucket, string key, byte[] data) =>
        new() { BucketName = bucket, Key = key, InputStream = new MemoryStream(data) };

    private static async Task<List<string>> VersionIds(AmazonS3Client s3, string bucket, string key)
    {
        var (versions, markers) = await S3ObjVerEstate.AllVersions(s3, bucket, key);
        return [.. versions.Concat(markers).Where(v => v.Key == key).Select(v => v.VersionId)];
    }

    /// <summary>The bucket's default retention once a read shows it; raises when it never does.</summary>
    private static async Task<object> AwaitDefaultRule(FidelityContext ctx, string bucket)
    {
        var budget = Math.Min(60.0, Math.Max(5.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var conf = await S3LockConfiguration.Read(ctx, bucket);
            if (conf.GetValueOrDefault("Rule") is Dictionary<string, object?> rule && rule.GetValueOrDefault("DefaultRetention") is { } retention)
            {
                return retention;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budget, $"the default retention never appeared; the bucket reads {Py.Repr(conf)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
