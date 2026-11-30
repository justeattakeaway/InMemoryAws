// Translated from behavioral/s3/check_s3_itc_single_tag_filter_round_trips_as_filter_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-single-tag-filter-round-trips-as-filter-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcSingleTagFilterRoundTripsAsFilterTag
{
    /// <summary>
    /// A lone tag filter round-trips as Filter.Tag, never promoted into an And block.
    /// The filter union has three arms; an emulator that normalises every filter into And (or drops
    /// it) changes which objects the configuration governs while still storing "a configuration".
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-single-tag-filter-round-trips-as-filter-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-tag-");
        var cfg = S3Fidelity.Tiering("tag-only", "Enabled", S3Fidelity.TieringTagFilter("department", "finance"), (90, "ARCHIVE_ACCESS"));
        var want = S3Fidelity.Boto(cfg);
        await S3Fidelity.PutTiering(s3, bucket, cfg);
        var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "tag-only"));
        var arms = (got.GetValueOrDefault("Filter") as Dictionary<string, object?> ?? []).Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            arms.SequenceEqual(["Tag"]),
            $"a lone tag filter must come back under exactly the `Tag` arm; Filter is {Py.Repr(got.GetValueOrDefault("Filter"))}");
        Ensure(Py.Equal(got, want), $"the stored document must read back verbatim {Py.Repr(want)}; got {Py.Repr(got)}");
    }
}
