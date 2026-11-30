// Translated from behavioral/s3/check_s3_metrics_cfg_single_tag_round_trips_as_filter_tag_not_as_and_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-single-tag-round-trips-as-filter-tag-not-as-and-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgSingleTagRoundTripsAsFilterTagNotAsAndTags
{
    /// <summary>
    /// One tag round-trips as the singular Filter.Tag with no And; two tags round-trip as
    /// Filter.And.Tags with no bare Tag beside it, on the same bucket. The two spellings are not
    /// interchangeable: a caller matching on one breaks if the predicate count is normalised away.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-single-tag-round-trips-as-filter-tag-not-as-and-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("OneTag", S3Fidelity.MetricsTag("priority", "high")));
        // Two predicates are required for `And`, so two tags is its cheapest legal form.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("TwoTags", S3Fidelity.MetricsAnd(null, ("priority", "high"), ("team", "core"))));
        var byId = (await S3Fidelity.MetricsConfigs(s3, bucket)).ToDictionary(c => (string)c["Id"]!, StringComparer.Ordinal);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(["OneTag", "TwoTags"]),
            $"the bucket must carry exactly the two configurations written; it carries {Py.Repr(ids)}");
        var one = byId["OneTag"].GetValueOrDefault("Filter") as Dictionary<string, object?>;
        Ensure(
            Py.Equal(one, S3Fidelity.Dict(("Tag", S3Fidelity.TagDict("priority", "high")))),
            "a single tag must round-trip as the SINGULAR Filter.Tag, exactly " +
            $"{{'Tag': {{'Key': 'priority', 'Value': 'high'}}}}; got {Py.Repr(one)}. Normalising it to " +
            "And.Tags changes the document every caller matching on Filter.Tag reads");
        Ensure(
            one is not null && !one.ContainsKey("And"),
            $"the one-tag configuration must not carry an And at all; its filter is {Py.Repr(one)}");
        var two = byId["TwoTags"].GetValueOrDefault("Filter") as Dictionary<string, object?>;
        Ensure(
            Py.Equal(two, S3Fidelity.Dict(("And", S3Fidelity.Dict(("Tags", new List<object?> { S3Fidelity.TagDict("priority", "high"), S3Fidelity.TagDict("team", "core") }))))),
            "two tags must round-trip as Filter.And.Tags, a list-of-maps in the order written; got " +
            $"{Py.Repr(two)} — this is the arm that stops the assertion above being satisfied by an emulator " +
            "that always emits the singular spelling");
        Ensure(
            two is not null && !two.ContainsKey("Tag"),
            $"the two-tag configuration must not also carry a singular Tag; its filter is {Py.Repr(two)}");
    }
}
