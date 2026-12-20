// Translated from behavioral/s3/check_put_object_retention_event_hold_reads_back_and_release_fixes_the_retain_until_date.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-retention-event-hold-reads-back-and-release-fixes-the-retain-until-date</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectRetentionEventHoldReadsBackAndReleaseFixesTheRetainUntilDate
{
    private const string Check = "put-object-retention-event-hold-reads-back-and-release-fixes-the-retain-until-date";
    private const int HoldDays = 2;

    /// <summary>Clock skew and the one-second resolution of the HTTP Date header.</summary>
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(5);

    /// <summary>Longer than twice the skew, so a date taken at release cannot pass for one taken while held.</summary>
    private static readonly TimeSpan HeldAdvance = TimeSpan.FromSeconds(11);

    private static readonly TimeSpan FixedPause = TimeSpan.FromSeconds(6);

    /// <summary>
    /// While an event hold put by PutObjectRetention is on, its retain-until date reads back as the
    /// read time plus its duration; releasing it fixes the date at the release time plus the duration.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-configure.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-retention-event-hold-reads-back-and-release-fixes-the-retain-until-date")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-evh-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var hold = TimeSpan.FromDays(HoldDays);
        const string key = "contract.txt";
        var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "signed" })).VersionId;
        var (_, put) = await S3Fidelity.WithHeaders(s3, () => s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = version,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, EventHold = "ON", EventHoldDuration = new EventHoldDuration { Days = HoldDays } },
        }));
        var (firstResponse, first) = await Retention(s3, bucket, key, version);
        var held = firstResponse.Retention;
        Ensure(held.Mode?.Value == "GOVERNANCE", $"held Mode reads back as {Py.Repr(held.Mode?.Value)}");
        Ensure(held.EventHold?.Value == "ON", $"held EventHold reads back as {Py.Repr(held.EventHold?.Value)}");
        Ensure(
            held.EventHoldDuration is { Days: HoldDays, Years: null },
            $"held EventHoldDuration reads back as Days {Py.Repr(held.EventHoldDuration?.Days)}, Years {Py.Repr(held.EventHoldDuration?.Years)}");
        var heldUntil = Utc(held.RetainUntilDate);
        Within("while held", heldUntil, ServedAt(put) + hold, ServedAt(first) + hold);

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = version });
        Ensure(
            (head.ObjectLockMode?.Value, head.ObjectLockEventHold?.Value, head.ObjectLockEventHoldDurationDays) == ("GOVERNANCE", "ON", HoldDays),
            $"HeadObject reports mode {Py.Repr(head.ObjectLockMode?.Value)}, hold {Py.Repr(head.ObjectLockEventHold?.Value)}, days {Py.Repr(head.ObjectLockEventHoldDurationDays)}");

        var yearly = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "ledger.txt", ContentBody = "open" })).VersionId;
        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = "ledger.txt",
            VersionId = yearly,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, EventHold = "ON", EventHoldDuration = new EventHoldDuration { Years = 1 } },
        });
        var byYears = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = "ledger.txt", VersionId = yearly })).Retention;
        Ensure(
            byYears.EventHoldDuration is { Years: 1, Days: null },
            $"a duration put in Years reads back as Days {Py.Repr(byYears.EventHoldDuration?.Days)}, Years {Py.Repr(byYears.EventHoldDuration?.Years)}");
        var yearlyHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "ledger.txt", VersionId = yearly });
        Ensure(
            (yearlyHead.ObjectLockEventHoldDurationYears, yearlyHead.ObjectLockEventHoldDurationDays) == (1, null),
            $"HeadObject reports years {Py.Repr(yearlyHead.ObjectLockEventHoldDurationYears)}, days {Py.Repr(yearlyHead.ObjectLockEventHoldDurationDays)}");

        // While held, the date follows the clock: poll until a read reports it well past the first one.
        var deadline = Deadline(ctx);
        DateTime? moved;
        Dictionary<string, string> later;
        while (true)
        {
            var (laterResponse, laterHeaders) = await Retention(s3, bucket, key, version);
            later = laterHeaders;
            moved = laterResponse.Retention?.RetainUntilDate is { } m ? Utc(m) : null;
            if (moved is { } value && value - heldUntil >= HeldAdvance)
            {
                break;
            }

            Ensure(
                deadline.Clock.Elapsed < deadline.Budget,
                $"while held, RetainUntilDate read {Iso(moved)} after {Iso(heldUntil)} as the target's clock reached {Iso(ServedAt(later))}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Within("while held, read later", moved, ServedAt(later) + hold, ServedAt(later) + hold);
        var (_, release) = await S3Fidelity.WithHeaders(s3, () => s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = version,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, EventHold = "OFF" },
        }));
        var (afterResponse, after) = await Retention(s3, bucket, key, version);
        var released = afterResponse.Retention;
        Ensure(released.EventHold?.Value == "OFF", $"released EventHold reads back as {Py.Repr(released.EventHold?.Value)}");
        Ensure(released.Mode?.Value == "GOVERNANCE", $"released Mode reads back as {Py.Repr(released.Mode?.Value)}");
        var releasedUntil = Utc(released.RetainUntilDate);
        Within("after release", releasedUntil, ServedAt(release) + hold, ServedAt(after) + hold);
        Ensure(
            releasedUntil - heldUntil >= HeldAdvance,
            $"the released date {Iso(releasedUntil)} is not at least {HeldAdvance.TotalSeconds:F0} s past the first held date {Iso(heldUntil)}");

        // Once released, the date no longer follows the clock: a read after a pause returns it unchanged.
        deadline = Deadline(ctx);
        GetObjectMetadataResponse releasedHead;
        while (true)
        {
            (releasedHead, var headHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = version }));
            if (ServedAt(headHeaders) - ServedAt(after) >= FixedPause)
            {
                break;
            }

            Ensure(deadline.Clock.Elapsed < deadline.Budget, $"the target's clock stayed at {Iso(ServedAt(headHeaders))} from {Iso(ServedAt(after))}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var fixedUntil = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = version })).Retention?.RetainUntilDate;
        Ensure(
            fixedUntil is { } f && Utc(f) == releasedUntil,
            $"after release, RetainUntilDate moved from {Iso(releasedUntil)} to {Iso(fixedUntil is { } x ? Utc(x) : null)}");
        Ensure(releasedHead.ObjectLockEventHold?.Value == "OFF", $"HeadObject after release reports hold {Py.Repr(releasedHead.ObjectLockEventHold?.Value)}");
        var headUntil = releasedHead.ObjectLockRetainUntilDate is { } h ? Utc(h) : (DateTime?)null;
        Ensure(headUntil == releasedUntil, $"HeadObject date {Iso(headUntil)} differs from GetObjectRetention date {Iso(releasedUntil)}");
    }

    private static Task<(GetObjectRetentionResponse Response, Dictionary<string, string> Headers)> Retention(AmazonS3Client s3, string bucket, string key, string version) =>
        S3Fidelity.WithHeaders(s3, () => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = version }));

    /// <summary><c>_served_at(resp)</c>: the target's own clock, the HTTP Date header of one response.</summary>
    private static DateTime ServedAt(Dictionary<string, string> headers) =>
        DateTime.ParseExact(headers["date"], "r", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    private static DateTime Utc(DateTime? value) => S3Fidelity.Utc(value);

    private static string Iso(DateTime? value) => value is { } v ? v.ToString("O", CultureInfo.InvariantCulture) : "None";

    private static void Within(string label, DateTime? got, DateTime low, DateTime high) =>
        Ensure(
            got is { } g && low - Skew <= g && g <= high + Skew,
            $"{label}: RetainUntilDate {Iso(got)} is outside [{Iso(low)}, {Iso(high)}] (plus {Skew.TotalSeconds:F0} s either side)");

    /// <summary><c>_deadline(ctx)</c>: max(1, min(30, time_left - 15)) seconds from now.</summary>
    private static (FidelityStopwatch Clock, TimeSpan Budget) Deadline(FidelityContext ctx) =>
        (FidelityTime.StartNew(), TimeSpan.FromSeconds(Math.Max(1.0, Math.Min(30.0, ctx.TimeLeftSeconds - 15.0))));
}
