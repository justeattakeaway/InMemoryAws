// Translated from behavioral/s3/check_metadata_annotation_table_update_unknown_state_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.metadata-annotation-table-update-unknown-state-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MetadataAnnotationTableUpdateUnknownStateRejected
{
    private const string Check = "metadata-annotation-table-update-unknown-state-rejected";
    private static readonly (string? Code, string? Message) BadState = ("InvalidRequest", "Request invalid");
    private static readonly (string? Code, string? Message) NoConfig = ("MetadataConfigurationNotFound", "The metadata configuration was not found");

    /// <summary>
    /// An annotation-table ConfigurationState other than ENABLED or DISABLED is refused as an
    /// invalid request before S3 looks for a metadata configuration, which the legal value then lacks.
    /// </summary>
    [Test]
    [DisplayName("s3.metadata-annotation-table-update-unknown-state-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annot-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var bad = await S3Fidelity.ErrorPair(() => S3Fidelity.UpdateAnnotationTable(s3, bucket, "PAUSED"), "the call was expected to be refused");
        Ensure(bad == BadState, $"ConfigurationState PAUSED gave {S3Fidelity.Repr(bad)}, expected {S3Fidelity.Repr(BadState)}");

        var legal = await S3Fidelity.ErrorPair(() => S3Fidelity.UpdateAnnotationTable(s3, bucket, "DISABLED"), "the call was expected to be refused");
        Ensure(
            legal == NoConfig,
            $"ConfigurationState DISABLED on a bucket with no metadata configuration gave {S3Fidelity.Repr(legal)}, expected {S3Fidelity.Repr(NoConfig)}");

        var read = await S3Fidelity.ErrorPair(
            () => s3.GetBucketMetadataConfigurationAsync(new GetBucketMetadataConfigurationRequest { BucketName = bucket }),
            "the call was expected to be refused");
        Ensure(read == NoConfig, $"GetBucketMetadataConfiguration gave {S3Fidelity.Repr(read)}, expected {S3Fidelity.Repr(NoConfig)}");
    }
}
