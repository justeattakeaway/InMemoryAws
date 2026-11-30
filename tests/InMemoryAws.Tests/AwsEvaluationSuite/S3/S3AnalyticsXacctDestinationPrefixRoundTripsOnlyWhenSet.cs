// Translated from behavioral/s3/check_s3_analytics_xacct_destination_prefix_round_trips_only_when_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-destination-prefix-round-trips-only-when-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctDestinationPrefixRoundTripsOnlyWhenSet
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// S3BucketDestination.Prefix round-trips when declared and stays ABSENT when it is not.
    /// Prefix sits beside BucketAccountId: a declared Prefix reads back verbatim without disturbing
    /// BucketAccountId, and an undeclared Prefix stays absent rather than coming back empty.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-destination-prefix-round-trips-only-when-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("pfx");

        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("WithPrefix", dest, account: Foreign, prefix: "exports/sca/"));
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("NoPrefix", dest, account: Foreign));

        var byId = await S3Fidelity.AnalyticsById(s3, bucket);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["NoPrefix", "WithPrefix"]), $"the bucket must list exactly the two configurations written; it lists {Py.Repr(ids)}");

        var withPrefix = S3Fidelity.AnalyticsDestinationOf(byId["WithPrefix"]);
        Ensure(
            Equals(withPrefix.GetValueOrDefault("Prefix"), "exports/sca/"),
            $"a declared destination Prefix must read back exactly; the destination reads {Py.Repr(withPrefix)}");
        Ensure(
            Equals(withPrefix.GetValueOrDefault("BucketAccountId"), Foreign),
            $"declaring a Prefix must not disturb the BucketAccountId beside it; got {Py.Repr(withPrefix)}");
        var noPrefix = S3Fidelity.AnalyticsDestinationOf(byId["NoPrefix"]);
        Ensure(
            !noPrefix.ContainsKey("Prefix"),
            $"an undeclared destination Prefix must stay ABSENT, not come back empty; the destination reads {Py.Repr(noPrefix)}");
    }
}
