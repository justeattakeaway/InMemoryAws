// Translated from behavioral/s3/check_s3_itc_list_orders_entries_by_id_not_by_write_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-list-orders-entries-by-id-not-by-write-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcListOrdersEntriesByIdNotByWriteOrder
{
    /// <summary>
    /// List reports configurations sorted by Id, not by write order.
    /// Written as zeta, alpha, mid, the configurations must come back alpha, mid, zeta; order matters
    /// to any caller that pages through the list or compares it across buckets.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-list-orders-entries-by-id-not-by-write-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-itc-ord-");
        List<string> written = ["zeta", "alpha", "mid"];
        foreach (var cid in written)
        {
            await S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering(cid, "Enabled", null, (90, "ARCHIVE_ACCESS")));
        }

        var ids = await S3Fidelity.TieringPageIds(s3, bucket);
        Ensure(ids.Count == written.Count, $"three configurations were written, List reports {Py.Repr(ids)}");
        var sorted = written.Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(sorted),
            $"List must order by Id ({Py.Repr(sorted)}), not by write order ({Py.Repr(written)}); got {Py.Repr(ids)}");
    }
}
