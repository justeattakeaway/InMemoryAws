// Translated from behavioral/s3/check_s3_itc_lifecycle_transition_and_metrics_configuration_create_no_tiering_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-lifecycle-transition-and-metrics-configuration-create-no-tiering-configuration</summary>
/// <remarks>
/// <c>_list_page</c> asserts which keys the List response has; the .NET SDK reports an absent list as
/// an empty one, so the port reads the response document's elements off the wire.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcLifecycleTransitionAndMetricsConfigurationCreateNoTieringConfiguration
{
    /// <summary>
    /// A lifecycle transition into INTELLIGENT_TIERING plus a metrics configuration does not create an
    /// Intelligent-Tiering configuration: List omits the list key, and both sub-resources read back.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-lifecycle-transition-and-metrics-configuration-create-no-tiering-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-env-");
        await S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("into-it", "data/", [(0, "INTELLIGENT_TIERING")]));
        await s3.PutBucketMetricsConfigurationAsync(new PutBucketMetricsConfigurationRequest
        {
            BucketName = bucket,
            MetricsId = "EntireBucketMetrics",
            MetricsConfiguration = new MetricsConfiguration { MetricsId = "EntireBucketMetrics" },
        });

        var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var summary = rules.Select(r => (object?)new List<object?> { r["ID"], r.GetValueOrDefault("Transitions") }).ToList();
        var want = new List<object?>
        {
            new List<object?> { "into-it", new List<object?> { new Dictionary<string, object?> { ["Days"] = 0, ["StorageClass"] = "INTELLIGENT_TIERING" } } },
        };
        Ensure(Py.Equal(summary, want), $"the lifecycle transition into INTELLIGENT_TIERING must read back as written; got {Py.Repr(rules)}");
        var metricsList = await s3.ListBucketMetricsConfigurationsAsync(new ListBucketMetricsConfigurationsRequest { BucketName = bucket });
        List<string> metrics = [.. (metricsList.MetricsConfigurationList ?? []).Select(m => m.MetricsId)];
        Ensure(metrics.SequenceEqual(["EntireBucketMetrics"]), $"the metrics configuration must be listed; got {Py.Repr(metrics)}");

        var page = await ListPage(ctx, bucket);
        Ensure(
            Py.Equal(page, new Dictionary<string, object?> { ["IsTruncated"] = false }),
            "neither a lifecycle transition into the class nor a metrics configuration is an "
            + $"Intelligent-Tiering configuration; List reports {Py.Repr(page)}");
    }

    /// <summary>
    /// <c>_list_page</c>: one ListBucketIntelligentTieringConfigurations page as botocore parses it,
    /// minus ResponseMetadata: which keys are present is part of the claim.
    /// </summary>
    private static async Task<Dictionary<string, object?>> ListPage(FidelityContext ctx, string bucket)
    {
        var body = await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "intelligent-tiering");
        var page = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var element in System.Xml.Linq.XElement.Parse(body).Elements())
        {
            var name = element.Name.LocalName;
            if (name == "IntelligentTieringConfiguration")
            {
                if (page.GetValueOrDefault("IntelligentTieringConfigurationList") is not List<object?> list)
                {
                    page["IntelligentTieringConfigurationList"] = list = [];
                }

                list.Add(element.Element(S3Fidelity.S3Xml + "Id")?.Value);
            }
            else
            {
                page[name] = name == "IsTruncated" ? element.Value == "true" : element.Value;
            }
        }

        return page;
    }
}
