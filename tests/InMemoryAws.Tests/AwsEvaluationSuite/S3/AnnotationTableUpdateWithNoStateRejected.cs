// Translated from behavioral/s3/check_annotation_table_update_with_no_state_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-table-update-with-no-state-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationTableUpdateWithNoStateRejected
{
    private const string Check = "annotation-table-update-with-no-state-rejected";

    private static double Cap(FidelityContext ctx, double wanted) => Math.Max(5.0, Math.Min(wanted, ctx.TimeLeftSeconds - 60.0));

    /// <summary><c>_until_journal_settles(ctx, s3, bucket, accept)</c>: re-reads the configuration until the journal status is one of <paramref name="accept"/>.</summary>
    private static async Task<MetadataConfigurationResult> UntilJournalSettles(FidelityContext ctx, IAmazonS3 s3, string bucket, params string[] accept)
    {
        var cap = Cap(ctx, 240.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var snapshot = await S3Fidelity.MetadataResult(s3, bucket);
            var journal = snapshot.JournalTableConfigurationResult;
            if (accept.Contains(journal.TableStatus, StringComparer.Ordinal))
            {
                return snapshot;
            }

            Ensure(journal.TableStatus != "FAILED", $"journal table reached FAILED: {S3Fidelity.Repr(journal)}");
            Ensure(clock.Elapsed.TotalSeconds < cap, $"journal table still {Py.Repr(journal.TableStatus)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task RemoveConfiguration(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var error = await FidelityContext.CaptureError(async () =>
        {
            await UntilJournalSettles(ctx, s3, bucket, "ACTIVE", "FAILED");
            await S3Fidelity.DeleteMetadataConfiguration(s3, bucket);
        });
        if (error is not null && error.Code != "MetadataConfigurationNotFound")
        {
            throw error.Exception;
        }
    }

    /// <summary>
    /// An annotation-table update whose body names no ConfigurationState is refused InvalidRequest
    /// on a bucket with a live metadata configuration and changes nothing; naming DISABLED succeeds.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UpdateBucketMetadataAnnotationTableConfiguration.html
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-table-update-with-no-state-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annnostate-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.CreateMetadataConfiguration(s3, bucket, "ENABLED", 7);
        ctx.OnCleanup(() => RemoveConfiguration(ctx, s3, bucket));
        var dest = (await s3.GetBucketMetadataConfigurationAsync(new GetBucketMetadataConfigurationRequest { BucketName = bucket }))
            .GetBucketMetadataConfigurationResult.MetadataConfigurationResult.DestinationResult;
        Ensure(dest.TableBucketArn is not null && dest.TableNamespace is not null, "the configuration names no table bucket and namespace");

        // A journal still CREATING refuses every update, so start from ACTIVE.
        var settled = await UntilJournalSettles(ctx, s3, bucket, "ACTIVE");
        var annotationBefore = S3Fidelity.Repr(settled.AnnotationTableConfigurationResult);

        var outcome = await S3Fidelity.ErrorPair(
            () => s3.UpdateBucketMetadataAnnotationTableConfigurationAsync(new UpdateBucketMetadataAnnotationTableConfigurationRequest
            {
                BucketName = bucket,
                AnnotationTableConfiguration = new AnnotationTableConfigurationUpdates(),
            }),
            "expected a refusal, the update was accepted");
        Ensure(outcome == ("InvalidRequest", "Request invalid"), $"an update with no ConfigurationState answered {S3Fidelity.Repr(outcome)}");

        var unchanged = await S3Fidelity.MetadataResult(s3, bucket);
        var annotationAfter = S3Fidelity.Repr(unchanged.AnnotationTableConfigurationResult);
        Ensure(annotationAfter == annotationBefore, $"the refused update moved the annotation entry from {annotationBefore} to {annotationAfter}");
        Ensure(
            unchanged.JournalTableConfigurationResult.TableStatus == "ACTIVE",
            $"journal left ACTIVE after the refusal: {S3Fidelity.Repr(unchanged.JournalTableConfigurationResult)}");

        await S3Fidelity.UpdateAnnotationTable(s3, bucket, "DISABLED");
        var cap = Cap(ctx, 60.0);
        var clock = FidelityTime.StartNew();
        AnnotationTableConfigurationResult? entry;
        while (true)
        {
            entry = (await S3Fidelity.MetadataResult(s3, bucket)).AnnotationTableConfigurationResult;
            if (entry?.ConfigurationState?.Value == "DISABLED" || clock.Elapsed.TotalSeconds > cap)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(entry?.ConfigurationState?.Value == "DISABLED", $"after the update naming DISABLED the annotation entry reads {S3Fidelity.Repr(entry)}");
    }
}
