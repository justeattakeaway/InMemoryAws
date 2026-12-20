// Translated from behavioral/s3/check_put_object_retention_event_hold_duration_past_its_maximum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-retention-event-hold-duration-past-its-maximum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectRetentionEventHoldDurationPastItsMaximumRejected
{
    private const string Check = "put-object-retention-event-hold-duration-past-its-maximum-rejected";

    /// <summary>
    /// An event hold duration is accepted at 36,500 days and at 100 years and refused one past each,
    /// and a refused put leaves the object's stored duration as it was.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-configure.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-retention-event-hold-duration-past-its-maximum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-evhmax-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        (string Key, string Unit, int Limit, string Message)[] cases =
        [
            ("by-days.txt", "Days", 36500, "Event hold duration must be at most 36500 days."),
            ("by-years.txt", "Years", 100, "Event hold duration must be at most 100 years."),
        ];
        foreach (var (key, unit, limit, message) in cases)
        {
            var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = unit })).VersionId;
            await Hold(s3, bucket, key, version, unit, limit);
            var stored = await Duration(s3, bucket, key, version);
            Ensure(stored == (unit, limit), $"a hold of {limit} {unit} reads back as {Repr(stored)}");
            var got = await S3Fidelity.ErrorPair(() => Hold(s3, bucket, key, version, unit, limit + 1), "the request was accepted");
            Ensure(got == ("InvalidArgument", message), $"a hold of {limit + 1} {unit} answered {S3Fidelity.Repr(got)}");
            var after = await Duration(s3, bucket, key, version);
            Ensure(after == (unit, limit), $"the refused {limit + 1} {unit} hold changed the stored duration to {Repr(after)}");
        }
    }

    private static Task<PutObjectRetentionResponse> Hold(IAmazonS3 s3, string bucket, string key, string version, string unit, int amount) =>
        s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = version,
            Retention = new ObjectLockRetention
            {
                Mode = ObjectLockRetentionMode.Governance,
                EventHold = "ON",
                EventHoldDuration = unit == "Days" ? new EventHoldDuration { Days = amount } : new EventHoldDuration { Years = amount },
            },
        });

    /// <summary><c>_duration</c>: the stored EventHoldDuration as its one (unit, amount), or null.</summary>
    private static async Task<(string Unit, int? Amount)?> Duration(IAmazonS3 s3, string bucket, string key, string version)
    {
        var duration = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = version })).Retention?.EventHoldDuration;
        return duration switch
        {
            null => null,
            { Days: { } days, Years: null } => ("Days", days),
            { Days: null, Years: { } years } => ("Years", years),
            _ => ("Days+Years", null),
        };
    }

    private static string Repr((string Unit, int? Amount)? duration) =>
        duration is { } d ? $"{{{Py.Repr(d.Unit)}: {Py.Repr(d.Amount)}}}" : "None";
}
