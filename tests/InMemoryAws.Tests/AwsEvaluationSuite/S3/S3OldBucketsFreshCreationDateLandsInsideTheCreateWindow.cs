// Translated from behavioral/s3/check_s3_old_buckets_fresh_creation_date_lands_inside_the_create_window.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-fresh-creation-date-lands-inside-the-create-window</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsFreshCreationDateLandsInsideTheCreateWindow
{
    /// <summary>Clock skew allowed between the client and the service, on top of S3's whole-second truncation.</summary>
    private const int SkewS = 5;

    /// <summary>
    /// A bucket created now reports a UTC CreationDate inside the window that bracketed the create,
    /// so a one-day cutoff classifies it as new rather than old.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-fresh-creation-date-lands-inside-the-create-window")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var east = ctx.S3Client("us-east-1");
        var t0 = FidelityTime.UtcNow.UtcDateTime;
        var name = await NewBucket(ctx, "sim2real-scn-oldb-win-", Regional(ctx));
        var t1 = FidelityTime.UtcNow.UtcDateTime;

        var entries = (await ListAll(east, name)).Where(b => b.BucketName == name).ToList();
        Ensure(entries.Count == 1, $"the new bucket {Py.Repr(name)} must list exactly once; got {Py.Repr(entries.Select(b => b.BucketName).ToList())}");
        // The SDK parses CreationDate as a UTC timestamp, so "a UTC datetime" holds by construction here.
        var created = S3Fidelity.Utc(entries[0].CreationDate);
        var lo = S3Fidelity.WholeSeconds(t0).AddSeconds(-SkewS);
        var hi = t1.AddSeconds(SkewS);
        Ensure(
            lo <= created && created <= hi,
            $"CreationDate {Iso(created)} must fall inside the create window "
            + $"[{Iso(lo)}, {Iso(hi)}]; a fixed or epoch date makes a fresh bucket look old");
        var cutoff = FidelityTime.UtcNow.UtcDateTime.AddDays(-1);
        Ensure(
            !(created < cutoff),
            $"a bucket created seconds ago ({Iso(created)}) must not count as created before the one-day cutoff {Iso(cutoff)}");
    }
}
