// Translated from behavioral/s3/check_put_object_event_hold_with_days_and_years_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-event-hold-with-days-and-years-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectEventHoldWithDaysAndYearsRejected
{
    private const string Check = "put-object-event-hold-with-days-and-years-rejected";
    private const string OneDuration = "x-amz-object-lock-event-hold:ON must be supplied with exactly one event hold duration (days or years).";

    /// <summary>
    /// A PutObject under an Object Lock event hold takes its duration in days or in years, never both:
    /// InvalidRequest refuses both at once and stores nothing, while days alone uploads a held object.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-event-hold-with-days-and-years-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-evhold-dy-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        // Far enough out to cover a one-year hold too, so only the duration pair can be refused.
        var until = S3Fidelity.WholeSeconds((FidelityTime.UtcNow + TimeSpan.FromDays(368)).UtcDateTime);
        PutObjectRequest Held(byte[] payload, int? days, int? years) => new()
        {
            BucketName = bucket,
            Key = "both-durations.txt",
            InputStream = new MemoryStream(payload),
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = until,
            ObjectLockEventHold = "ON",
            ObjectLockEventHoldDurationDays = days,
            ObjectLockEventHoldDurationYears = years,
        };

        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(Held("two durations"u8.ToArray(), 3, 1)),
            "S3 stored the upload it should refuse");
        Ensure(code == "InvalidRequest", $"days and years together were refused with {Py.Repr(code)}");
        Ensure(message == OneDuration, $"days and years together were refused with message {Py.Repr(message)}");
        var left = await Keys(s3, bucket);
        Ensure(left.Count == 0, $"the refused upload left versions {Py.Repr(left)}");

        var body = "one duration in days"u8.ToArray();
        await s3.PutObjectAsync(Held(body, 3, null));
        var head = await s3.GetObjectMetadataAsync(bucket, "both-durations.txt");
        var held = (head.ObjectLockMode?.Value, head.ObjectLockEventHold?.Value, head.ObjectLockEventHoldDurationDays, head.ObjectLockEventHoldDurationYears);
        Ensure(held == ("GOVERNANCE", "ON", 3, null), $"the days-only upload reads back (mode, hold, days, years) = {Py.Repr(held)}");
        var got = await S3Fidelity.GetBytes(s3, bucket, "both-durations.txt");
        Ensure(got.SequenceEqual(body), $"the held object read back {Py.Repr(got)}");
        var listed = await Keys(s3, bucket);
        Ensure(listed.SequenceEqual(["both-durations.txt"]), $"after the accepted upload the bucket lists {Py.Repr(listed)}");
    }

    private static async Task<List<string>> Keys(AmazonS3Client s3, string bucket)
    {
        var (versions, markers) = await S3Fidelity.AllVersions(s3, bucket);
        return [.. versions.Concat(markers).Select(v => v.Key).Order(StringComparer.Ordinal)];
    }
}
