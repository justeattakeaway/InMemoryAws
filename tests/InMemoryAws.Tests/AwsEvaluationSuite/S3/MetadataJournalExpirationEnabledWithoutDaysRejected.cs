// Translated from behavioral/s3/check_metadata_journal_expiration_enabled_without_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.metadata-journal-expiration-enabled-without-days-rejected</summary>
/// <remarks>
/// The check's cleanup also deletes the S3 Tables tables and namespace the configuration wrote to;
/// S3 Tables is not emulated, so the port leaves that cleanup out.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class MetadataJournalExpirationEnabledWithoutDaysRejected
{
    private const string Check = "metadata-journal-expiration-enabled-without-days-rejected";
    private const string DaysRequiredMsg =
        "When RecordExpiration is set to ENABLED, the Days value must be specified. This value must "
        + "be a whole number from 7 to 2147483647. Specify a valid Days value, and then try again.";

    /// <summary>
    /// A journal table whose record expiration is ENABLED with no Days is refused and creates no
    /// metadata configuration; the same request with Days 7 is accepted and reads back as 7 days.
    /// </summary>
    [Test]
    [DisplayName("s3.metadata-journal-expiration-enabled-without-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mdjexp-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.CreateMetadataConfiguration(s3, bucket, "ENABLED"), "the call was accepted, expected a refusal");
        Ensure(got == ("InvalidRequest", DaysRequiredMsg), $"ENABLED with no Days gave {S3Fidelity.Repr(got)}");

        var absent = await S3Fidelity.ErrorPair(
            () => s3.GetBucketMetadataConfigurationAsync(new GetBucketMetadataConfigurationRequest { BucketName = bucket }),
            "the call was accepted, expected a refusal");
        Ensure(
            absent == ("MetadataConfigurationNotFound", "The metadata configuration was not found"),
            $"after the refused create, GetBucketMetadataConfiguration gave {S3Fidelity.Repr(absent)}");

        await S3Fidelity.CreateMetadataConfiguration(s3, bucket, "ENABLED", 7);
        ctx.OnCleanup(() => S3Fidelity.SafeDeleteMetadataConfiguration(s3, bucket));

        var result = await JournalOnceActive(s3, bucket, Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0)));
        var expiration = result.JournalTableConfigurationResult.RecordExpiration;
        Ensure(
            S3Fidelity.Repr(expiration) == "{'Expiration': 'ENABLED', 'Days': 7}",
            $"the accepted journal configuration reads back as {S3Fidelity.Repr(expiration)}");
    }

    /// <summary><c>_journal_once_active(s3, bucket, budget_s)</c>: polls until the journal table is ACTIVE.</summary>
    private static async Task<MetadataConfigurationResult> JournalOnceActive(IAmazonS3 s3, string bucket, double budgetS)
    {
        var elapsed = FidelityTime.StartNew();
        while (true)
        {
            var result = await S3Fidelity.MetadataResult(s3, bucket);
            var last = result.JournalTableConfigurationResult;
            var status = last?.TableStatus;
            if (status == "ACTIVE")
            {
                return result;
            }

            Ensure(status != "FAILED", $"journal table reached terminal status FAILED; error {S3Fidelity.Repr(last?.Error)}");
            Ensure(elapsed.Elapsed.TotalSeconds <= budgetS, $"journal table not ACTIVE within {budgetS:F0}s; last {S3Fidelity.Repr(last)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
