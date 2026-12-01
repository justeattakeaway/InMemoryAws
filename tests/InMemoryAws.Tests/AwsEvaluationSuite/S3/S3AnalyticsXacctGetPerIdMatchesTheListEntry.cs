// Translated from behavioral/s3/check_s3_analytics_xacct_get_per_id_matches_the_list_entry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-get-per-id-matches-the-list-entry</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctGetPerIdMatchesTheListEntry
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// GetBucketAnalyticsConfiguration returns, for every Id, the same document List returned.
    /// Get and List are separate operations with separate serializers; the claim is that they agree
    /// document for document across every export shape — foreign, owner, unstated, and none.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-get-per-id-matches-the-list-entry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("get");
        AnalyticsConfiguration[] arms =
        [
            S3Fidelity.AnalyticsExport("Foreign", dest, account: Foreign, prefix: "sca/"),
            S3Fidelity.AnalyticsExport("Owner", dest, account: owner),
            S3Fidelity.AnalyticsExport("Unstated", dest),
            S3Fidelity.AnalyticsWithoutExport("NoExport", S3Fidelity.AnalyticsPrefixFilter("tmp/")),
        ];
        foreach (var cfg in arms)
        {
            await S3Fidelity.PutAnalytics(s3, bucket, cfg);
        }

        var listed = (await S3Fidelity.AnalyticsConfigs(s3, bucket)).Select(S3Fidelity.Boto).ToList();
        Ensure(
            listed.Count == arms.Length,
            $"the bucket must list exactly {arms.Length} configurations; it lists {Py.Repr(listed.Select(c => c.GetValueOrDefault("Id")).ToList())}");
        foreach (var entry in listed)
        {
            var id = (string)entry["Id"]!;
            var got = S3Fidelity.Boto(await S3Fidelity.GetAnalytics(s3, bucket, id));
            Ensure(Py.Equal(got, entry), $"{id}: Get must return the same document the list returned; list {Py.Repr(entry)}, get {Py.Repr(got)}");
        }
    }
}
