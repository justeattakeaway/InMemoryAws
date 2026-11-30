// Translated from behavioral/s3/check_s3_metrics_cfg_tag_filter_value_may_be_the_empty_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-tag-filter-value-may-be-the-empty-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgTagFilterValueMayBeTheEmptyString
{
    /// <summary>
    /// A metrics tag filter with Value "" is accepted and round-trips beside a normal sibling.
    /// Both satisfy `Filter.Tag || Filter.And.Tags`, which tests tag presence, not its value.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-tag-filter-value-may-be-the-empty-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("EmptyValue", S3Fidelity.MetricsTag("priority", "")));
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("NormalValue", S3Fidelity.MetricsTag("priority", "high")));
        var byId = (await S3Fidelity.MetricsConfigs(s3, bucket)).ToDictionary(c => (string)c["Id"]!, StringComparer.Ordinal);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(["EmptyValue", "NormalValue"]),
            $"the bucket must carry exactly the two configurations written; it carries {Py.Repr(ids)} — " +
            "an empty tag value must not cause the configuration to be dropped at the write");
        var emptyValue = S3Fidelity.TagDict("priority", "");
        var empty = byId["EmptyValue"].GetValueOrDefault("Filter");
        Ensure(
            Py.Equal(empty, S3Fidelity.Dict(("Tag", emptyValue))),
            $"a tag filter with an empty Value must round-trip as exactly {{'Tag': {Py.Repr(emptyValue)}}}; got " +
            $"{Py.Repr(empty)}. Dropping the member, or the Value, silently removes this bucket from the answer");
        var normalValue = S3Fidelity.TagDict("priority", "high");
        var normal = byId["NormalValue"].GetValueOrDefault("Filter");
        Ensure(
            Py.Equal(normal, S3Fidelity.Dict(("Tag", normalValue))),
            $"the normally-valued sibling must round-trip as {{'Tag': {Py.Repr(normalValue)}}}, so the assertion " +
            $"above is not satisfied by an emulator echoing whatever it was last sent; got {Py.Repr(normal)}");
        var selected = (await S3Fidelity.MetricsConfigs(s3, bucket)).Where(HasTagFilter).Select(c => (string)c["Id"]!).Order(StringComparer.Ordinal).ToList();
        Ensure(
            selected.SequenceEqual(["EmptyValue", "NormalValue"]),
            "both configurations must satisfy `Filter.Tag || Filter.And.Tags`, because the predicate " +
            $"tests presence rather than value; it selected {Py.Repr(selected)}");
    }

    /// <summary>
    /// True when the filter holds a single Tag, or an And carrying Tags.
    /// A null test rather than truthiness, so an empty-string tag Value still counts.
    /// </summary>
    private static bool HasTagFilter(Dictionary<string, object?> cfg)
    {
        var filter = cfg.GetValueOrDefault("Filter") as Dictionary<string, object?> ?? [];
        return filter.GetValueOrDefault("Tag") is not null
            || (filter.GetValueOrDefault("And") as Dictionary<string, object?>)?.GetValueOrDefault("Tags") is not null;
    }
}
