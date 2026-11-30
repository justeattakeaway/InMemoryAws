// Translated from behavioral/s3/check_s3_analytics_xacct_analysis_without_data_export_reads_back_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-analysis-without-data-export-reads-back-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctAnalysisWithoutDataExportReadsBackEmpty
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// A storage-class analysis configuration sent without DataExport reads back with an empty
    /// StorageClassAnalysis, no default export filled in, while a sibling configuration on the same bucket
    /// keeps the DataExport it was sent.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-analysis-without-data-export-reads-back-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");

        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsWithoutExport("AnalyseOnly"));
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Exporting", S3Fidelity.AnalyticsDestinationArn("exp"), account: Foreign));

        var byId = await S3Fidelity.AnalyticsById(s3, bucket);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["AnalyseOnly", "Exporting"]), $"the bucket must list exactly the two configurations written; it lists {Py.Repr(ids)}");
        Ensure(
            Py.Equal(byId["AnalyseOnly"], new Dictionary<string, object?> { ["Id"] = "AnalyseOnly", ["StorageClassAnalysis"] = new Dictionary<string, object?>() }),
            "a configuration written with an empty StorageClassAnalysis must read back as exactly that — " +
            $"no DataExport skeleton, no Filter; got {Py.Repr(byId["AnalyseOnly"])}");
        var exp = S3Fidelity.Dig(byId["Exporting"], "StorageClassAnalysis");
        Ensure(
            exp.Keys.Order(StringComparer.Ordinal).SequenceEqual(["DataExport"]),
            "the control: the exporting sibling must keep its DataExport, so the empty one above is a " +
            $"preserved shape and not a store that drops the member; got {Py.Repr(exp)}");
    }
}
