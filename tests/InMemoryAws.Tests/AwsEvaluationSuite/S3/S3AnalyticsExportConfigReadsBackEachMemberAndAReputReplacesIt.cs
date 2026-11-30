// Translated from behavioral/s3/check_s3_analytics_export_config_reads_back_each_member_and_a_reput_replaces_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-export-config-reads-back-each-member-and-a-reput-replaces-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsExportConfigReadsBackEachMemberAndAReputReplacesIt
{
    private const string Check = "s3-analytics-export-config-reads-back-each-member-and-a-reput-replaces-it";

    /// <summary>
    /// GetBucketAnalyticsConfiguration returns every member a full PutBucketAnalyticsConfiguration
    /// set, and a second put under the same Id replaces the whole document rather than merging it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-export-config-reads-back-each-member-and-a-reput-replaces-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var partition = ctx.CallerArn.Split(':')[1];
        var source = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-sca-src-");
        var export = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-sca-dst-");
        var exportArn = $"arn:{partition}:s3:::{export}";

        // The export bucket admits S3's analytics delivery from the source bucket only.
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = export,
            Policy = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "AnalyticsExportFromSource",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                    ["Action"] = "s3:PutObject",
                    ["Resource"] = $"{exportArn}/analysis/*",
                    ["Condition"] = new JsonObject
                    {
                        ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:{partition}:s3:::{source}" },
                        ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account, ["s3:x-amz-acl"] = "bucket-owner-full-control" },
                    },
                }),
            }.ToJsonString(),
        });

        const string configId = "ledger-cold-tiering";
        var first = S3Fidelity.AnalyticsExport(
            configId, exportArn, account: ctx.Account, prefix: "analysis/",
            filter: S3Fidelity.AnalyticsAndFilter("reports/", ("team", "ledger"), ("tier", "cold")));
        await S3Fidelity.PutAnalytics(s3, source, first);

        var got = S3Fidelity.Boto(await S3Fidelity.GetAnalytics(s3, source, configId));
        Ensure(Equals(got.GetValueOrDefault("Id"), configId), $"Id read back as {Py.Repr(got.GetValueOrDefault("Id"))}");
        var conj = S3Fidelity.Dig(got, "Filter", "And");
        Ensure(Equals(conj.GetValueOrDefault("Prefix"), "reports/"), $"Filter.And.Prefix read back as {Py.Repr(conj)}");
        var tagPairs = ((conj.GetValueOrDefault("Tags") as List<object?>) ?? [])
            .Cast<Dictionary<string, object?>>()
            .Select(t => ((string?)t["Key"], (string?)t["Value"]))
            .Order()
            .ToList();
        Ensure(Py.Equal(tagPairs, new[] { ("team", "ledger"), ("tier", "cold") }), $"Filter.And.Tags read back as {Py.Repr(tagPairs)}");
        var filter = S3Fidelity.Dig(got, "Filter");
        Ensure(filter.Keys.SequenceEqual(["And"]), $"Filter carries members beyond And: {Py.Repr(filter)}");
        var dataExport = S3Fidelity.Dig(got, "StorageClassAnalysis", "DataExport");
        Ensure(Equals(dataExport.GetValueOrDefault("OutputSchemaVersion"), "V_1"), $"OutputSchemaVersion read back as {Py.Repr(dataExport)}");
        var dest = S3Fidelity.AnalyticsDestinationOf(got);
        Ensure(Equals(dest.GetValueOrDefault("Format"), "CSV"), $"destination Format read back as {Py.Repr(dest)}");
        Ensure(Equals(dest.GetValueOrDefault("BucketAccountId"), ctx.Account), "destination BucketAccountId is not the caller's account");
        Ensure(Equals(dest.GetValueOrDefault("Bucket"), exportArn), "destination Bucket is not the export bucket's ARN");
        Ensure(Equals(dest.GetValueOrDefault("Prefix"), "analysis/"), $"destination Prefix read back as {Py.Repr(dest.GetValueOrDefault("Prefix"))}");

        var second = S3Fidelity.AnalyticsWithoutExport(configId, S3Fidelity.AnalyticsPrefixFilter("archive/"));
        await S3Fidelity.PutAnalytics(s3, source, second);

        var replaced = S3Fidelity.Boto(await S3Fidelity.GetAnalytics(s3, source, configId));
        Ensure(
            Py.Equal(replaced.GetValueOrDefault("Filter"), new Dictionary<string, object?> { ["Prefix"] = "archive/" }),
            $"the second put should leave only its prefix filter, got {Py.Repr(replaced.GetValueOrDefault("Filter"))}");
        var analysis = S3Fidelity.Dig(replaced, "StorageClassAnalysis");
        Ensure(!analysis.ContainsKey("DataExport"), $"the export from the first put survived the second: {Py.Repr(analysis)}");

        var listed = (await S3Fidelity.ListAnalyticsPage(s3, source)).AnalyticsConfigurationList ?? throw Fail("KeyError: 'AnalyticsConfigurationList'");
        var listedIds = listed.Select(c => c.AnalyticsId).ToList();
        Ensure(listedIds.SequenceEqual([configId]), $"the bucket should list one configuration under {Py.Repr(configId)}, got {Py.Repr(listedIds)}");
        var listedFilter = S3Fidelity.Boto(listed[0].AnalyticsFilter);
        Ensure(Py.Equal(listedFilter, new Dictionary<string, object?> { ["Prefix"] = "archive/" }), $"the listed entry kept {Py.Repr(listedFilter)}");
    }
}
