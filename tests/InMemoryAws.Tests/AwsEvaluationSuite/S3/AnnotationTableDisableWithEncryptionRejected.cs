// Translated from behavioral/s3/check_annotation_table_disable_with_encryption_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-table-disable-with-encryption-rejected</summary>
/// <remarks>
/// The check's cleanup also deletes the S3 Tables tables and namespace the configuration wrote
/// (<c>s3tables:ListTables</c>, <c>DeleteTable</c>, <c>DeleteNamespace</c>); S3 Tables is not
/// emulated, and the cloud keeps no such tables, so the port leaves that cleanup out.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationTableDisableWithEncryptionRejected
{
    private const string Check = "annotation-table-disable-with-encryption-rejected";

    /// <summary>
    /// Disabling a bucket's metadata annotation table while also passing an encryption setting is
    /// refused with InvalidRequest and changes nothing; the same disable without encryption is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-table-disable-with-encryption-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annenc-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.CreateMetadataConfiguration(s3, bucket, "ENABLED", 7);
        ctx.OnCleanup(() => DropConfiguration(ctx, s3, bucket));

        var before = await JournalActive(ctx, s3, bucket);
        var beforeAnnotation = S3Fidelity.Repr(before.AnnotationTableConfigurationResult);

        var got = await S3Fidelity.ErrorPair(
            () => s3.UpdateBucketMetadataAnnotationTableConfigurationAsync(new UpdateBucketMetadataAnnotationTableConfigurationRequest
            {
                BucketName = bucket,
                AnnotationTableConfiguration = new AnnotationTableConfigurationUpdates
                {
                    ConfigurationState = "DISABLED",
                    EncryptionConfiguration = new MetadataTableEncryptionConfiguration { SseAlgorithm = "AES256" },
                },
            }),
            "the call was accepted");
        Ensure(
            got == ("InvalidRequest",
                "When you're disabling an annotation table, you can't change its encryption "
                + "configuration. To disable the annotation table, remove the encryption configuration "
                + "from the request, and then try again."),
            $"disabling with an encryption setting answered {S3Fidelity.Repr(got)}");

        var after = await S3Fidelity.MetadataResult(s3, bucket);
        var afterAnnotation = S3Fidelity.Repr(after.AnnotationTableConfigurationResult);
        Ensure(afterAnnotation == beforeAnnotation, $"the refused update changed the annotation table from {beforeAnnotation} to {afterAnnotation}");

        await S3Fidelity.UpdateAnnotationTable(s3, bucket, "DISABLED");
        var final = await S3Fidelity.MetadataResult(s3, bucket);
        var state = final.AnnotationTableConfigurationResult?.ConfigurationState?.Value;
        Ensure(state == "DISABLED", $"after the accepted disable the annotation table is {Py.Repr(state)}");
        Ensure(
            final.JournalTableConfigurationResult?.TableStatus == "ACTIVE",
            $"the journal table left ACTIVE: {S3Fidelity.Repr(final.JournalTableConfigurationResult)}");
    }

    /// <summary><c>_bounded(ctx, cap_s)</c>: the cap, held under the runner's remaining time less 45 s, never below 5 s.</summary>
    private static double Bounded(FidelityContext ctx, double capS) => Math.Max(5.0, Math.Min(capS, ctx.TimeLeftSeconds - 45.0));

    /// <summary><c>_journal_active(ctx, s3, bucket)</c>: polls until the journal table is ACTIVE; FAILED or the deadline fails the check.</summary>
    private static async Task<MetadataConfigurationResult> JournalActive(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var deadline = Bounded(ctx, 180.0);
        var elapsed = FidelityTime.StartNew();
        while (true)
        {
            var result = await S3Fidelity.MetadataResult(s3, bucket);
            var status = result.JournalTableConfigurationResult?.TableStatus;
            if (status == "ACTIVE")
            {
                return result;
            }

            Ensure(status != "FAILED", $"the journal table failed: {S3Fidelity.Repr(result.JournalTableConfigurationResult)}");
            Ensure(elapsed.Elapsed.TotalSeconds < deadline, $"the journal table is still {Py.Repr(status)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>_drop_configuration(ctx, s3, bucket)</c>: deletes the configuration once its journal table has left CREATING.</summary>
    private static async Task DropConfiguration(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var deadline = Bounded(ctx, 120.0);
        var elapsed = FidelityTime.StartNew();
        var error = await FidelityContext.CaptureError(async () =>
        {
            while ((await S3Fidelity.MetadataResult(s3, bucket)).JournalTableConfigurationResult?.TableStatus == "CREATING")
            {
                Ensure(elapsed.Elapsed.TotalSeconds <= deadline, $"the journal table of {bucket} stayed CREATING");
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }

            await S3Fidelity.DeleteMetadataConfiguration(s3, bucket);
        });
        if (error is not null && error.Code != "MetadataConfigurationNotFound")
        {
            throw error.Exception;
        }
    }
}
