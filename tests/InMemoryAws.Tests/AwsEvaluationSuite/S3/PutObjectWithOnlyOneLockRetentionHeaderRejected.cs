// Translated from behavioral/s3/check_put_object_with_only_one_lock_retention_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-with-only-one-lock-retention-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectWithOnlyOneLockRetentionHeaderRejected
{
    private const string Check = "put-object-with-only-one-lock-retention-header-rejected";
    private const string Key = "ledger/entry.txt";
    private const string BothRequired = "x-amz-object-lock-retain-until-date and x-amz-object-lock-mode must both be supplied";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("retained ledger entry\n");

    /// <summary>
    /// An upload naming a lock mode without a retain-until date, or the reverse, is refused and
    /// stores nothing; the same upload naming both stores the object under that retention.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-with-only-one-lock-retention-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-lockhdr-");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        var lockConfiguration = (await s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket })).ObjectLockConfiguration;
        Ensure(
            lockConfiguration?.ObjectLockEnabled?.Value == "Enabled" && lockConfiguration.Rule is null,
            $"a bucket created with Object Lock should be enabled with no default rule, got enabled {Py.Repr(lockConfiguration?.ObjectLockEnabled?.Value)}, "
            + $"rule {(lockConfiguration?.Rule is null ? "absent" : "present")}");

        var retainUntil = S3Fidelity.WholeSeconds(FidelityTime.UtcNow.UtcDateTime.AddDays(1));

        var modeOnly = await Refusal(() => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Body),
            ObjectLockMode = ObjectLockMode.Governance,
        }));
        Ensure(modeOnly == ("InvalidArgument", BothRequired), $"a mode without a retain-until date answered {S3Fidelity.Repr(modeOnly)}");
        var versions = await VersionsOf(s3, bucket, Key);
        Ensure(versions.Count == 0, $"the refused mode-only upload left {versions.Count} version(s)");

        var dateOnly = await Refusal(() => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Body),
            ObjectLockRetainUntilDate = retainUntil,
        }));
        Ensure(dateOnly == ("InvalidArgument", BothRequired), $"a retain-until date without a mode answered {S3Fidelity.Repr(dateOnly)}");
        versions = await VersionsOf(s3, bucket, Key);
        Ensure(versions.Count == 0, $"the refused date-only upload left {versions.Count} version(s)");

        var stored = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Body),
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = retainUntil,
        });
        var version = stored.VersionId;
        versions = await VersionsOf(s3, bucket, Key);
        Ensure(versions.SequenceEqual([version]), $"after one accepted upload the key holds {versions.Count} versions");
        var retention = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = Key, VersionId = version })).Retention;
        Ensure(retention.Mode?.Value == "GOVERNANCE", $"stored retention mode is {Py.Repr(retention.Mode?.Value)}");
        var storedUntil = S3Fidelity.Utc(retention.RetainUntilDate);
        Ensure(storedUntil == retainUntil, $"stored retain-until is {Stamp(storedUntil)}, sent {Stamp(retainUntil)}");
        using var read = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = version });
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.AsSpan().SequenceEqual(Body), $"the retained object reads back as {Py.Repr(body)}");
    }

    /// <summary><c>_refusal(fn)</c>: the (code, message) <paramref name="call"/> is refused with.</summary>
    private static Task<(string? Code, string? Message)> Refusal(Func<Task> call) =>
        S3Fidelity.ClientError(call, "the upload was expected to be refused but succeeded");

    /// <summary><c>_versions_of(s3, bucket, key)</c>: every version and delete-marker id stored under <paramref name="key"/>.</summary>
    private static async Task<List<string>> VersionsOf(IAmazonS3 s3, string bucket, string key)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        return [.. (listing.Versions ?? []).Where(v => v.Key == key).Select(v => v.VersionId)];
    }

    private static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
