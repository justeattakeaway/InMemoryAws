// Translated from behavioral/s3/check_s3_analytics_xacct_foreign_bucket_account_id_round_trips_verbatim.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-foreign-bucket-account-id-round-trips-verbatim</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctForeignBucketAccountIdRoundTripsVerbatim
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// A data export naming a foreign BucketAccountId reads back unchanged through Get and List.
    /// The nested S3BucketDestination must keep the foreign account verbatim, not flatten, drop or
    /// rewrite it to the caller's account.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-foreign-bucket-account-id-round-trips-verbatim")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("xacct");
        var sentConfiguration = S3Fidelity.AnalyticsExport("CrossAccountExport", dest, account: Foreign);
        var sent = S3Fidelity.Boto(sentConfiguration);
        await S3Fidelity.PutAnalytics(s3, bucket, sentConfiguration);

        var got = S3Fidelity.Boto(await S3Fidelity.GetAnalytics(s3, bucket, "CrossAccountExport"));
        Ensure(
            Py.Equal(got, sent),
            "GetBucketAnalyticsConfiguration must return the declared document unchanged — nested " +
            "S3BucketDestination, foreign BucketAccountId, CSV, V_1, and no members that were not sent; " +
            $"sent {Py.Repr(sent)}, got {Py.Repr(got)}");

        var listed = (await S3Fidelity.AnalyticsConfigs(s3, bucket)).Select(S3Fidelity.Boto).ToList();
        Ensure(
            listed.Count == 1,
            $"the bucket must list exactly the one configuration written; it lists {Py.Repr(listed.Select(c => c.GetValueOrDefault("Id")).ToList())}");
        Ensure(
            Py.Equal(listed[0], sent),
            "the ListBucketAnalyticsConfigurations entry must be the same document as the write — the " +
            $"task reads the LIST, not Get; sent {Py.Repr(sent)}, listed {Py.Repr(listed[0])}");
        var account = S3Fidelity.AnalyticsDestinationOf(listed[0]).GetValueOrDefault("BucketAccountId");
        Ensure(
            Equals(account, Foreign),
            $"the listed BucketAccountId must be the foreign account exactly as declared, as a string; got {Py.Repr(account)}");
    }
}
