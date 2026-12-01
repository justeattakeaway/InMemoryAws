// Translated from behavioral/s3/check_metadata_journal_expiration_disabled_with_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.metadata-journal-expiration-disabled-with-days-rejected</summary>
/// <remarks>
/// The check's cleanup also deletes the S3 Tables tables and namespace the configuration left in
/// the AWS managed table bucket; S3 Tables is not emulated, so the port leaves that cleanup out.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class MetadataJournalExpirationDisabledWithDaysRejected
{
    private const string Check = "metadata-journal-expiration-disabled-with-days-rejected";
    private static readonly (string? Code, string? Message) ExpectedRefusal = (
        "InvalidRequest",
        "When RecordExpiration is set to DISABLED, the Days value must not be specified. "
        + "Either set RecordExpiration to ENABLED, or remove the Days value, and then try again.");

    /// <summary>
    /// A journal table update that disables record expiration but still names Days is refused and
    /// leaves the stored expiration as it was; enabling with Days, then disabling without, both apply.
    /// </summary>
    [Test]
    [DisplayName("s3.metadata-journal-expiration-disabled-with-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-journal-exp-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.CreateMetadataConfiguration(s3, bucket, "ENABLED", 30);
        ctx.OnCleanup(() => S3Fidelity.SafeDeleteMetadataConfiguration(s3, bucket));
        var active = await WaitJournal(ctx, s3, bucket, j => j.TableStatus == "ACTIVE", "the journal table ACTIVE");
        Ensure(
            S3Fidelity.Repr(active.RecordExpiration) == "{'Expiration': 'ENABLED', 'Days': 30}",
            $"the journal table was created with expiration {S3Fidelity.Repr(active.RecordExpiration)}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.UpdateJournal(s3, bucket, "DISABLED", 7), "the call was expected to be refused");
        Ensure(got == ExpectedRefusal, $"DISABLED with Days answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(ExpectedRefusal)}");
        var unchanged = (await Journal(s3, bucket)).RecordExpiration;
        Ensure(
            S3Fidelity.Repr(unchanged) == "{'Expiration': 'ENABLED', 'Days': 30}",
            $"the refused update changed the stored expiration to {S3Fidelity.Repr(unchanged)}");

        await S3Fidelity.UpdateJournal(s3, bucket, "ENABLED", 7);
        await WaitJournal(
            ctx, s3, bucket,
            j => S3Fidelity.Repr(j.RecordExpiration) == "{'Expiration': 'ENABLED', 'Days': 7}",
            "the journal expiration ENABLED for 7 days");

        await S3Fidelity.UpdateJournal(s3, bucket, "DISABLED");
        var disabled = await WaitJournal(
            ctx, s3, bucket,
            j => j.RecordExpiration?.Expiration?.Value == "DISABLED",
            "the journal expiration DISABLED");
        Ensure(disabled.RecordExpiration.Days is null, $"disabling expiration without Days stored {S3Fidelity.Repr(disabled.RecordExpiration)}");
    }

    private static async Task<JournalTableConfigurationResult> Journal(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.MetadataResult(s3, bucket)).JournalTableConfigurationResult;

    /// <summary><c>_wait_journal(ctx, s3, bucket, want, what)</c>: polls the journal table until <paramref name="want"/> holds.</summary>
    private static async Task<JournalTableConfigurationResult> WaitJournal(
        FidelityContext ctx, IAmazonS3 s3, string bucket, Func<JournalTableConfigurationResult, bool> want, string what)
    {
        var deadline = Math.Max(30.0, ctx.TimeLeftSeconds - 90.0);
        var elapsed = FidelityTime.StartNew();
        while (true)
        {
            var last = await Journal(s3, bucket);
            if (want(last))
            {
                return last;
            }

            if (last.TableStatus == "FAILED" || elapsed.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what} never held; last journal read {S3Fidelity.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
