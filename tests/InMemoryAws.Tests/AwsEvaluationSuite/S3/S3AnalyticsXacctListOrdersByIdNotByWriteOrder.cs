// Translated from behavioral/s3/check_s3_analytics_xacct_list_orders_by_id_not_by_write_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-list-orders-by-id-not-by-write-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctListOrdersByIdNotByWriteOrder
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// ListBucketAnalyticsConfigurations returns configurations in byte Id order, not write order.
    /// A single-page reader sees whichever configurations sort first by Id, not whichever were written
    /// first; an emulator that preserves insertion order returns a different set on page one.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-list-orders-by-id-not-by-write-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-ord-");
        var dest = S3Fidelity.AnalyticsDestinationArn("ord");
        // Deliberately neither sorted nor reverse-sorted, and mixing case, digits, '-', '_' and '.'.
        string[] written = ["m-mid", "Zeta", "a.first", "0-digit", "b_under", "Alpha", "z-last", "9-nine"];
        foreach (var cfgId in written)
        {
            await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport(cfgId, dest, account: Foreign));
        }

        var listed = await S3Fidelity.AnalyticsIds(s3, bucket);
        var sorted = written.Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.Order(StringComparer.Ordinal).SequenceEqual(sorted),
            $"the bucket must list exactly the {written.Length} configurations written; it lists {Py.Repr(listed)}");
        Ensure(
            listed.SequenceEqual(sorted),
            "the list must be in Id order (byte order: digits, upper case, lower case), not write order; " +
            $"wrote {Py.Repr(written)}, listed {Py.Repr(listed)}, expected {Py.Repr(sorted)}");
    }
}
