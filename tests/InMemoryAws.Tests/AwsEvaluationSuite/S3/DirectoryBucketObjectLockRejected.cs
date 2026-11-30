// Translated from behavioral/s3/check_directory_bucket_object_lock_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-object-lock-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketObjectLockRejected
{
    private const string Check = "directory-bucket-object-lock-rejected";

    private static readonly (string?, string?) NoLocks = ("NotImplemented", "This bucket does not support Object Locks.");

    /// <summary>
    /// A directory bucket refuses Object Lock: reading or putting its lock configuration is
    /// refused, a later upload carries no retention, and a locked upload stores nothing, while a
    /// lock-enabled general purpose bucket reports Enabled.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-object-lock-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var s3 = ctx.S3;

        var general = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-dblock-gp-");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = general, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        var lockConfiguration = (await s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = general })).ObjectLockConfiguration;
        Ensure(
            lockConfiguration?.ObjectLockEnabled?.Value == "Enabled",
            $"a bucket created with Object Lock reported {Py.Repr(lockConfiguration?.ObjectLockEnabled?.Value)}");

        var (directory, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dblock-");

        var got = await S3Fidelity.ErrorPair(
            () => control.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = directory }),
            "the call went through but should be refused");
        Ensure(got == NoLocks, $"reading a directory bucket's Object Lock configuration gave {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.ErrorPair(
            () => control.PutObjectLockConfigurationAsync(new PutObjectLockConfigurationRequest
            {
                BucketName = directory,
                ObjectLockConfiguration = new ObjectLockConfiguration
                {
                    ObjectLockEnabled = ObjectLockEnabled.Enabled,
                    Rule = new ObjectLockRule { DefaultRetention = new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, Days = 1 } },
                },
            }),
            "the call went through but should be refused");
        Ensure(got == NoLocks, $"setting a directory bucket's Object Lock configuration gave {S3Fidelity.Repr(got)}");

        // Had the refused default retention been stored, this upload would carry its mode and date.
        const string plain = "plain.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = plain, ContentBody = "unlocked" });
        var body = await S3Fidelity.GetBytes(s3, directory, plain);
        Ensure(body.SequenceEqual("unlocked"u8.ToArray()), $"the unlocked object read back as {Py.Repr(body)}");
        var head = await s3.GetObjectMetadataAsync(directory, plain);
        var retention = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (head.ObjectLockMode is { } mode && !string.IsNullOrEmpty(mode.Value))
        {
            retention["ObjectLockMode"] = mode.Value;
        }

        if (head.ObjectLockRetainUntilDate is { } until)
        {
            retention["ObjectLockRetainUntilDate"] = until;
        }

        Ensure(retention.Count == 0, $"an upload after the refused lock configuration carried {Py.Repr(retention)}");

        const string locked = "locked.txt";
        got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = directory,
                Key = locked,
                ContentBody = "locked",
                ObjectLockMode = ObjectLockMode.Governance,
                ObjectLockRetainUntilDate = FidelityTime.UtcNow.UtcDateTime.AddDays(1),
            }),
            "the call went through but should be refused");
        Ensure(got == NoLocks, $"an upload carrying Object Lock retention to a directory bucket gave {S3Fidelity.Repr(got)}");
        var keys = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = directory })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys.SequenceEqual([plain]), $"the directory bucket holds {Py.Repr(keys)} after the refused upload");
    }
}
