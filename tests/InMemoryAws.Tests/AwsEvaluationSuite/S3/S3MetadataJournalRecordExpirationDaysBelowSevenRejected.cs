// Translated from behavioral/s3/check_s3_metadata_journal_record_expiration_days_below_seven_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metadata-journal-record-expiration-days-below-seven-rejected</summary>
/// <remarks>
/// The check's cleanup also deletes the S3 Tables tables and namespace the configuration wrote to;
/// S3 Tables is not emulated, so the port leaves that cleanup out.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3MetadataJournalRecordExpirationDaysBelowSevenRejected
{
    private const string Check = "s3-metadata-journal-record-expiration-days-below-seven-rejected";
    private static readonly (string? Code, string? Message) DaysRule = (
        "InvalidRequest",
        "When RecordExpiration is set to ENABLED, the Days value must be specified. This value must "
        + "be a whole number from 7 to 2147483647. Specify a valid Days value, and then try again.");

    /// <summary>
    /// A journal table's RecordExpiration Days must be a whole number from 7: Days 6 is refused
    /// and leaves expiration DISABLED, while Days 7 and 2147483647 are accepted and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metadata-journal-record-expiration-days-below-seven-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-journaldays-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.CreateMetadataConfiguration(s3, bucket, "DISABLED");
        ctx.OnCleanup(() => S3Fidelity.SafeDeleteMetadataConfiguration(s3, bucket));
        // Journal updates are refused until the table leaves CREATING.
        var journal = await AwaitActive(s3, bucket, Math.Max(30.0, Math.Min(300.0, ctx.TimeLeftSeconds / 3)));
        Ensure(
            S3Fidelity.Repr(journal.RecordExpiration) == "{'Expiration': 'DISABLED'}",
            $"new journal table RecordExpiration {S3Fidelity.Repr(journal.RecordExpiration)}, expected DISABLED");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.UpdateJournal(s3, bucket, "ENABLED", 6), "the update was accepted");
        Ensure(got == DaysRule, $"Days 6 answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(DaysRule)}");
        var afterRefusal = (await Journal(s3, bucket)).RecordExpiration;
        Ensure(
            S3Fidelity.Repr(afterRefusal) == "{'Expiration': 'DISABLED'}",
            $"after the refused Days 6 the journal reads {S3Fidelity.Repr(afterRefusal)}, expected it unchanged");

        foreach (var days in new[] { 7, 2147483647 })
        {
            await S3Fidelity.UpdateJournal(s3, bucket, "ENABLED", days);
            var read = (await Journal(s3, bucket)).RecordExpiration;
            Ensure(
                S3Fidelity.Repr(read) == $"{{'Expiration': 'ENABLED', 'Days': {days}}}",
                $"after Days {days} the journal reads {S3Fidelity.Repr(read)}, expected ENABLED with {days} days");
        }
    }

    private static async Task<Amazon.S3.Model.JournalTableConfigurationResult> Journal(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.MetadataResult(s3, bucket)).JournalTableConfigurationResult;

    /// <summary><c>_await_active(s3, bucket, budget_s)</c>: polls the journal table until ACTIVE.</summary>
    private static async Task<Amazon.S3.Model.JournalTableConfigurationResult> AwaitActive(IAmazonS3 s3, string bucket, double budgetS)
    {
        var elapsed = FidelityTime.StartNew();
        while (true)
        {
            var journal = await Journal(s3, bucket);
            if (journal.TableStatus == "ACTIVE")
            {
                return journal;
            }

            Ensure(journal.TableStatus != "FAILED", $"journal table failed: {S3Fidelity.Repr(journal)}");
            Ensure(elapsed.Elapsed.TotalSeconds <= budgetS, $"journal table not ACTIVE after {budgetS:F0}s: {S3Fidelity.Repr(journal)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
