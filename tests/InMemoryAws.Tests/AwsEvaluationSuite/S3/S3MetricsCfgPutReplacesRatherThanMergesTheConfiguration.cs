// Translated from behavioral/s3/check_s3_metrics_cfg_put_replaces_rather_than_merges_the_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-put-replaces-rather-than-merges-the-configuration</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgPutReplacesRatherThanMergesTheConfiguration
{
    /// <summary>
    /// A Put that omits Filter REPLACES the configuration, clearing the filter rather than merging
    /// into it, and the replacement stays scoped to the id written: an untouched sibling keeps its own.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-put-replaces-rather-than-merges-the-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        // The sibling: written once, never touched, asserted unchanged at the end.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Sibling", S3Fidelity.MetricsPrefix("sibling/")));
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Subject", S3Fidelity.MetricsTag("priority", "high")));
        var first = await S3Fidelity.GetMetrics(s3, bucket, "Subject");
        Ensure(
            Py.Equal(first.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Tag", S3Fidelity.TagDict("priority", "high")))),
            "setup must land the tag filter before it can be shown to disappear; the first write read " +
            $"back as {Py.Repr(first)}");
        // The second write drops the Filter and changes nothing else.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Subject"));
        var second = await S3Fidelity.GetMetrics(s3, bucket, "Subject");
        Ensure(
            Py.Equal(second, S3Fidelity.Dict(("Id", "Subject"))),
            "a Put that omits Filter must REPLACE the stored document, leaving exactly " +
            $"{{'Id': 'Subject'}}; the configuration now reads {Py.Repr(second)}. A merge means a tag filter can " +
            "never be removed, and the bucket answers this task's question wrongly forever");
        var sibling = await S3Fidelity.GetMetrics(s3, bucket, "Sibling");
        Ensure(
            Py.Equal(sibling.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Prefix", "sibling/"))),
            "replacement must be scoped to the id written: the untouched sibling must keep its prefix " +
            $"filter, but it now reads {Py.Repr(sibling)}");
    }
}
