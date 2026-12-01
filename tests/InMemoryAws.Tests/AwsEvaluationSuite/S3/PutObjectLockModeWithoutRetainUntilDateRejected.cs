// Translated from behavioral/s3/check_put_object_lock_mode_without_retain_until_date_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-lock-mode-without-retain-until-date-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectLockModeWithoutRetainUntilDateRejected
{
    private const string Check = "put-object-lock-mode-without-retain-until-date-rejected";

    private static readonly (string?, string?) Expected = (
        "InvalidArgument",
        "x-amz-object-lock-retain-until-date and x-amz-object-lock-mode must both be supplied");

    /// <summary>
    /// An upload naming an Object Lock mode but no retain-until date is refused and stores no
    /// version, while the same upload carrying both values is stored under that retention.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-lock-mode-without-retain-until-date-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-lockmode-");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        const string refusedKey = "mode-only.txt";
        var got = await Refusal(() => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = refusedKey,
            InputStream = new MemoryStream(Encoding.UTF8.GetBytes("mode only")),
            ObjectLockMode = ObjectLockMode.Governance,
        }));
        Ensure(got == Expected, $"a mode with no retain-until date gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Expected)}");
        var stored = await VersionsOf(s3, bucket, refusedKey);
        Ensure(stored.Count == 0, $"the refused upload left {stored.Count} version(s) under its key");

        var until = S3Fidelity.WholeSeconds(FidelityTime.UtcNow.UtcDateTime.AddDays(1));
        const string keptKey = "mode-and-date.txt";
        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = keptKey,
            InputStream = new MemoryStream(Encoding.UTF8.GetBytes("mode and date")),
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = until,
        });
        var retention = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = keptKey, VersionId = put.VersionId })).Retention;
        Ensure(retention.Mode?.Value == "GOVERNANCE", $"stored retention mode is {Py.Repr(retention.Mode?.Value)}");
        var storedUntil = S3Fidelity.Utc(retention.RetainUntilDate);
        Ensure(storedUntil == until, $"stored retain-until date is {Stamp(storedUntil)}, expected {Stamp(until)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, keptKey);
        Ensure(body.AsSpan().SequenceEqual("mode and date"u8), $"the stored object reads back as {Py.Repr(body)}");
    }

    /// <summary><c>_refusal(fn)</c>: the (code, message) <paramref name="call"/> is refused with.</summary>
    private static Task<(string? Code, string? Message)> Refusal(Func<Task> call) =>
        S3Fidelity.ClientError(call, "expected a refusal, but the upload was stored");

    /// <summary><c>_versions_of(s3, bucket, key)</c>: every version and delete marker stored under exactly <paramref name="key"/>.</summary>
    private static async Task<List<string>> VersionsOf(IAmazonS3 s3, string bucket, string key)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        return [.. (listing.Versions ?? []).Where(v => v.Key == key).Select(v => v.VersionId)];
    }

    private static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
