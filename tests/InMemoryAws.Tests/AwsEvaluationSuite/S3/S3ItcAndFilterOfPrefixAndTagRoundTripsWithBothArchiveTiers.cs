// Translated from behavioral/s3/check_s3_itc_and_filter_of_prefix_and_tag_round_trips_with_both_archive_tiers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-and-filter-of-prefix-and-tag-round-trips-with-both-archive-tiers</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcAndFilterOfPrefixAndTagRoundTripsWithBothArchiveTiers
{
    /// <summary>
    /// A prefix-plus-tag Intelligent-Tiering filter round-trips nested under Filter.And with both
    /// archive tiers, identically through Get and as the single List entry.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-and-filter-of-prefix-and-tag-round-trips-with-both-archive-tiers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-and-");
        var cfg = S3Fidelity.Tiering(
            "MyIntelligentTieringConfig",
            "Enabled",
            S3Fidelity.TieringAndFilter("documents/", ("department", "finance")),
            (90, "ARCHIVE_ACCESS"),
            (180, "DEEP_ARCHIVE_ACCESS"));
        var want = S3Fidelity.Boto(cfg);
        await S3Fidelity.PutTiering(s3, bucket, cfg);

        var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, cfg.IntelligentTieringId));
        Ensure(Py.Equal(got, want), $"GetBucketIntelligentTieringConfiguration must return the stored document {Py.Repr(want)}; got {Py.Repr(got)}");

        var listed = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bucket));
        var entries = listed.GetValueOrDefault("IntelligentTieringConfigurationList") as List<object?> ?? [];
        Ensure(entries.Count == 1, $"one configuration was stored, List reports {entries.Count}: {Py.Repr(entries)}");
        Ensure(Py.Equal(entries[0], want), $"the List entry must equal the stored document; got {Py.Repr(entries[0])}");
        Ensure(
            Equals(listed.GetValueOrDefault("IsTruncated"), false),
            $"one entry cannot be a truncated page; IsTruncated={Py.Repr(listed.GetValueOrDefault("IsTruncated"))}");
    }
}
