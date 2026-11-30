// Translated from behavioral/s3/check_restore_tier_upgrade_that_changes_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-tier-upgrade-that-changes-days-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreTierUpgradeThatChangesDaysRejected
{
    private const string Check = "restore-tier-upgrade-that-changes-days-rejected";
    private const string Key = "cold/ledger-2019.bin";
    private static readonly byte[] Body = "archived ledger rows for an upgraded retrieval"u8.ToArray();

    /// <summary>
    /// While a Bulk restore runs, a faster-tier request that also changes Days is refused and the
    /// restore stays ongoing; the same upgrade keeping the original Days is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-tier-upgrade-that-changes-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rtud-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.PutArchived(s3, bucket, Key, Body);
        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(head.StorageClass?.Value == "GLACIER", $"object stored as {Py.Repr(head.StorageClass?.Value)}");

        Task<int> Restore(string tier, int days) => S3Fidelity.RestoreStatus(s3, bucket, Key, days, tier);

        var started = await Restore("Bulk", 3);
        Ensure(started == 202, $"the Bulk restore answered HTTP {started}, expected 202");

        // _restore_marker: the Restore header once S3 reports one, within the check's budget.
        var deadline = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        string? marker;
        while (true)
        {
            marker = await S3Fidelity.RestoreHeader(s3, bucket, Key);
            if (!string.IsNullOrEmpty(marker))
            {
                break;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail("HeadObject never reported a Restore header after RestoreObject");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(marker == "ongoing-request=\"true\"", $"Restore header after the Bulk request: {Py.Repr(marker)}");

        var (code, message) = await S3Fidelity.ErrorPair(() => Restore("Standard", 5), "the request was expected to be refused but was accepted");
        Ensure(code == "RestoreAlreadyInProgress", $"a Standard upgrade that also changed Days from 3 to 5 answered {Py.Repr(code)}");
        Ensure(message == "Object restore is already in progress", $"the refused upgrade said {Py.Repr(message)}");
        var afterRefusal = await S3Fidelity.RestoreHeader(s3, bucket, Key);
        Ensure(afterRefusal == "ongoing-request=\"true\"", $"after the refused request the Restore header read {Py.Repr(afterRefusal)}");

        var upgraded = await Restore("Standard", 3);
        Ensure(upgraded == 202, $"the Standard upgrade keeping Days=3 answered HTTP {upgraded}, expected 202");
        var (final, finalRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, Key);
        Ensure(finalRestore == "ongoing-request=\"true\"", $"after the accepted upgrade the Restore header read {Py.Repr(finalRestore)}");
        Ensure(final.StorageClass?.Value == "GLACIER", $"storage class became {Py.Repr(final.StorageClass?.Value)}");
    }
}
