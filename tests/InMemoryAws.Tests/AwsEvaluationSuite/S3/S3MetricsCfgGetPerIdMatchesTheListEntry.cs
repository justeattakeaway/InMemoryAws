// Translated from behavioral/s3/check_s3_metrics_cfg_get_per_id_matches_the_list_entry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-get-per-id-matches-the-list-entry</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgGetPerIdMatchesTheListEntry
{
    /// <summary>
    /// One list call and N per-id calls are two routes to the same documents and must agree exactly,
    /// including on whether the optional Filter member is present at all, for every legal filter shape.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-get-per-id-matches-the-list-entry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-scn-met-");
        // Four configurations spanning every legal filter shape, so a per-id read that reconstructs a
        // document from a template rather than returning what was stored diverges on at least one.
        var shapes = new Dictionary<string, MetricsFilter?>(StringComparer.Ordinal)
        {
            ["NoFilter"] = null,
            ["PrefixOnly"] = S3Fidelity.MetricsPrefix("important/"),
            ["SingleTag"] = S3Fidelity.MetricsTag("priority", "high"),
            ["PrefixAndTags"] = S3Fidelity.MetricsAnd("important/", ("priority", "high"), ("team", "core")),
        };
        foreach (var (cfgId, filter) in shapes)
        {
            await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics(cfgId, filter));
        }

        var listed = (await S3Fidelity.MetricsConfigs(s3, bucket)).ToDictionary(c => (string)c["Id"]!, StringComparer.Ordinal);
        var shapeIds = shapes.Keys.Order(StringComparer.Ordinal).ToList();
        var listedIds = listed.Keys.Order(StringComparer.Ordinal).ToList();
        // Cardinality BEFORE the loop: an empty mapping makes every comparison below vacuous.
        Ensure(listedIds.SequenceEqual(shapeIds), $"the list must report exactly {Py.Repr(shapeIds)}; it reported {Py.Repr(listedIds)}");
        var fetched = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var cfgId in shapeIds)
        {
            fetched[cfgId] = await S3Fidelity.GetMetrics(s3, bucket, cfgId);
        }

        var fetchedIds = fetched.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            fetchedIds.SequenceEqual(listedIds),
            $"N per-id reads resolved {Py.Repr(fetchedIds)} while the single list call resolved {Py.Repr(listedIds)}");
        foreach (var cfgId in shapeIds)
        {
            Ensure(
                Py.Equal(fetched[cfgId], listed[cfgId]),
                $"the per-id read of {Py.Repr(cfgId)} returned {Py.Repr(fetched[cfgId])} but the list entry for the " +
                $"same configuration is {Py.Repr(listed[cfgId])} — two routes to one document must agree, " +
                "including on whether Filter is present at all");
        }
    }

    private const string Check = "s3-metrics-cfg-get-per-id-matches-the-list-entry";
}
