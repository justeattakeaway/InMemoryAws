// Translated from behavioral/s3/check_s3_lifecycle_tag_expiry_date_is_upload_day_plus_days_rounded_to_the_next_utc_midnight.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-expiry-date-is-upload-day-plus-days-rounded-to-the-next-utc-midnight</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagExpiryDateIsUploadDayPlusDaysRoundedToTheNextUtcMidnight
{
    /// <summary>
    /// x-amz-expiration's expiry-date is LastModified + Days, rounded UP to the next 00:00 UTC. Two tag
    /// rules (1 and 4 days) each stamp their own object with their own rule-id and date.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-expiry-date-is-upload-day-plus-days-rounded-to-the-next-utc-midnight")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        (string Id, Tag Tag, int Days)[] periods =
        [
            ("one-day", S3Fidelity.LifecycleTag("shouldDelete", "true"), 1),
            ("four-day", S3Fidelity.LifecycleTag("retention", "short"), 4),
        ];
        await PutRules(s3, bucket, [.. periods.Select(p => Expiring(p.Id, TagFilter(p.Tag), p.Days))]);
        await AwaitRules(s3, bucket, periods.Select(p => p.Id), "both period rules are readable");

        foreach (var (rid, tag, _) in periods)
        {
            await PutObject(s3, bucket, rid, $"{tag.Key}={tag.Value}");
        }

        foreach (var (rid, _, days) in periods)
        {
            var header = await AwaitRuleId(s3, bucket, rid, rid);
            var (expiry, named) = ParseExpiration(header);
            Ensure(named == rid, $"object {Py.Repr(rid)} must be stamped by its own rule; header {Py.Repr(header)}");
            var modified = S3Fidelity.Utc((await s3.GetObjectMetadataAsync(bucket, rid)).LastModified);
            var due = modified.AddDays(days);
            var want = DateTime.SpecifyKind(due.Date.AddDays(1), DateTimeKind.Utc);
            Ensure(
                expiry == want,
                $"rule {Py.Repr(rid)} ({days} day(s)) on an object last modified {Iso(modified)} must expire "
                + $"at {Iso(want)} (LastModified + Days, rounded up to the next UTC midnight); the "
                + $"header says {Iso(expiry)} ({Py.Repr(header)})");
        }
    }

    private static string Iso(DateTime when) => when.ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);
}
