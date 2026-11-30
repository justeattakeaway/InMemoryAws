// Translated from behavioral/s3/check_s3_metrics_cfg_prefix_only_filter_carries_no_tag_and_no_and.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-prefix-only-filter-carries-no-tag-and-no-and</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgPrefixOnlyFilterCarriesNoTagAndNoAnd
{
    /// <summary>
    /// Re-putting a tag-filtered configuration as prefix-only replaces the Tag, not merges it in:
    /// the survivor is a bare Filter.Prefix carrying neither Tag nor And. An untouched sibling proves
    /// the replacement is scoped to the id re-put, not a bucket-wide reset.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-prefix-only-filter-carries-no-tag-and-no-and")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        // The sibling: written once as tag-filtered, never touched, asserted unchanged at the end.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Sibling", S3Fidelity.MetricsTag("team", "core")));
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Subject", S3Fidelity.MetricsTag("priority", "high")));
        var first = await S3Fidelity.GetMetrics(s3, bucket, "Subject");
        Ensure(
            Py.Equal(first.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Tag", S3Fidelity.TagDict("priority", "high")))),
            "setup must land the tag filter before it can be shown to disappear; the first write read " +
            $"back as {Py.Repr(first)}");
        // Re-put Subject as prefix-only: the tag must go, not merge into an And.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Subject", S3Fidelity.MetricsPrefix("important/")));
        var second = await S3Fidelity.GetMetrics(s3, bucket, "Subject");
        Ensure(
            Py.Equal(second.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Prefix", "important/"))),
            "a Put that replaces Tag with Prefix must land exactly {'Prefix': 'important/'}; got " +
            $"{Py.Repr(second.GetValueOrDefault("Filter"))}. A merge would wrap both predicates under And, or leave the stale " +
            "Tag behind, and either survivor still matches a tag predicate it should fail");
        var filter = (Dictionary<string, object?>)second["Filter"]!;
        Ensure(
            !filter.ContainsKey("Tag") && !filter.ContainsKey("And"),
            "the replaced filter must carry neither the old Tag nor an And wrapper; it carries " +
            $"{Py.Repr(filter)}");
        var sibling = await S3Fidelity.GetMetrics(s3, bucket, "Sibling");
        Ensure(
            Py.Equal(sibling.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Tag", S3Fidelity.TagDict("team", "core")))),
            "the replacement above must be scoped to Subject alone; the untouched sibling now reads " +
            $"{Py.Repr(sibling)}");
    }
}
