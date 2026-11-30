// Translated from behavioral/s3/check_restored_copy_expiry_is_days_after_completion_rounded_up_to_utc_midnight.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restored-copy-expiry-is-days-after-completion-rounded-up-to-utc-midnight</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoredCopyExpiryIsDaysAfterCompletionRoundedUpToUtcMidnight
{
    private const string Check = "restored-copy-expiry-is-days-after-completion-rounded-up-to-utc-midnight";
    private const int Days = 2;

    /// <summary>
    /// A restored copy of a GLACIER object expires at the first 00:00 UTC after its completion
    /// time plus the requested Days, and the restored copy serves the original bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.restored-copy-expiry-is-days-after-completion-rounded-up-to-utc-midnight")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the Expedited restore at most time_left() - 15 s, about 45 s under the runner's 60-second emulator budget, and an Expedited restore takes 1 minute at the fastest AWS documents (1-5 minutes)")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstexp-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "archive/ledger.txt";
        var body = "ledger line one\nledger line two\n"u8.ToArray();
        await S3Fidelity.PutArchived(s3, bucket, key, body);

        var requested = FidelityTime.UtcNow;
        await S3Fidelity.RestoreStatus(s3, bucket, key, Days, "Expedited");
        var (header, pendingAt) = await AwaitRestored(ctx, s3, bucket, key, requested);
        var observed = FidelityTime.UtcNow;

        var expiry = S3Fidelity.RestoreExpiry(header) ?? throw Fail($"a completed restore carries no expiry-date: {Py.Repr(header)}");
        Ensure(expiry.TimeOfDay == TimeSpan.Zero, $"the expiry {expiry:O} is not at midnight UTC");
        // The restore completed after the last read that saw it ongoing and before the read that saw
        // it complete, so the expiry is bounded by the midnights after those instants plus Days.
        var span = TimeSpan.FromDays(Days);
        var earliest = S3Fidelity.NextUtcMidnight(pendingAt + span);
        var latest = S3Fidelity.NextUtcMidnight(observed + span);
        Ensure(
            earliest <= expiry && expiry <= latest,
            $"expiry {expiry:O} lies outside {earliest:O}..{latest:O}, the next midnights after the last ongoing read+{Days}d and the completed read+{Days}d");

        using var got = await s3.GetObjectAsync(bucket, key);
        Ensure((await S3Fidelity.ReadBody(got)).SequenceEqual(body), "the restored copy does not serve the archived bytes");
        Ensure(got.StorageClass?.Value == "GLACIER", $"the restored object reports storage class {Py.Repr(got.StorageClass?.Value)}");
    }

    /// <summary>
    /// <c>_await_restored</c>: the completed restore's Restore header and the latest instant it was
    /// still ongoing (taken before the last read that saw it ongoing; the request time without one).
    /// </summary>
    private static async Task<(string Header, DateTimeOffset PendingAt)> AwaitRestored(
        FidelityContext ctx, AmazonS3Client s3, string bucket, string key, DateTimeOffset requested)
    {
        var budget = Math.Max(1.0, Math.Min(1500.0, ctx.TimeLeftSeconds - 15.0));
        var clock = FidelityTime.StartNew();
        var delay = 2.0;
        var pendingAt = requested;
        while (true)
        {
            var asked = FidelityTime.UtcNow;
            var header = await S3Fidelity.RestoreHeader(s3, bucket, key) ?? "";
            if (header.Contains("ongoing-request=\"false\"", StringComparison.Ordinal))
            {
                return (header, pendingAt);
            }

            pendingAt = asked;
            if (clock.Elapsed.TotalSeconds + delay > budget)
            {
                throw Fail($"the restore had not completed within {budget:F0}s: {Py.Repr(header)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            // Backs off because an expedited restore takes minutes, keeping the read count small.
            delay = Math.Min(delay * 1.6, 20.0);
        }
    }
}
