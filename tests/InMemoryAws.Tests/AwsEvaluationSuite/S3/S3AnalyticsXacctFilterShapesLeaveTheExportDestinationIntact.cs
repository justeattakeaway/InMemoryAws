// Translated from behavioral/s3/check_s3_analytics_xacct_filter_shapes_leave_the_export_destination_intact.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-filter-shapes-leave-the-export-destination-intact</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctFilterShapesLeaveTheExportDestinationIntact
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// Analytics configurations with each Filter spelling (Prefix alone, one Tag, an And of both) read
    /// back with that exact Filter and with their cross-account DataExport unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-filter-shapes-leave-the-export-destination-intact")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("flt");
        var filters = new Dictionary<string, AnalyticsFilter>(StringComparer.Ordinal)
        {
            ["ByPrefix"] = S3Fidelity.AnalyticsPrefixFilter("logs/"),
            ["ByTag"] = S3Fidelity.AnalyticsTagFilter("team", "analytics"),
            ["ByBoth"] = S3Fidelity.AnalyticsAndFilter("logs/", ("team", "analytics")),
        };
        var sent = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var (cfgId, filt) in filters)
        {
            var cfg = S3Fidelity.AnalyticsExport(cfgId, dest, account: Foreign, filter: filt);
            sent[cfgId] = S3Fidelity.Boto(cfg);
            await S3Fidelity.PutAnalytics(s3, bucket, cfg);
        }

        var byId = await S3Fidelity.AnalyticsById(s3, bucket);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(filters.Keys.Order(StringComparer.Ordinal)),
            $"the bucket must list exactly the three filtered configurations; it lists {Py.Repr(ids)}");
        foreach (var (cfgId, filt) in filters)
        {
            var want = S3Fidelity.Boto(filt);
            var gotFilter = byId[cfgId].GetValueOrDefault("Filter");
            Ensure(
                Py.Equal(gotFilter, want),
                $"{cfgId}: the Filter must read back in the spelling it was written in; sent {Py.Repr(want)}, got {Py.Repr(gotFilter)}");
            Ensure(
                Py.Equal(byId[cfgId]["StorageClassAnalysis"], sent[cfgId]["StorageClassAnalysis"]),
                $"{cfgId}: a Filter must not disturb the cross-account export beside it; sent " +
                $"{Py.Repr(sent[cfgId]["StorageClassAnalysis"])}, got {Py.Repr(byId[cfgId]["StorageClassAnalysis"])}");
        }
    }
}
