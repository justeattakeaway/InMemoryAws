// Translated from behavioral/s3/check_metadata_annotation_table_enable_without_role_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.metadata-annotation-table-enable-without-role-rejected</summary>
/// <remarks>
/// The check's cleanup also deletes the S3 Tables tables and namespace the configuration left in
/// the AWS managed table bucket; S3 Tables is not emulated, so the port leaves that cleanup out.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class MetadataAnnotationTableEnableWithoutRoleRejected
{
    private const string Check = "metadata-annotation-table-enable-without-role-rejected";
    private static readonly (string? Code, string? Message) NoRole = (
        "InvalidRequest",
        "When AnnotationTableConfiguration is set to ENABLED, Role must be specified. "
        + "Specify a valid Role ARN, and then try again.");

    /// <summary>
    /// Enabling a bucket's annotation table for the first time without a Role is refused
    /// InvalidRequest and leaves it DISABLED, while setting it DISABLED needs no Role.
    /// </summary>
    [Test]
    [DisplayName("s3.metadata-annotation-table-enable-without-role-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annotate-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.CreateMetadataConfiguration(s3, bucket, "DISABLED");
        ctx.OnCleanup(() => S3Fidelity.SafeDeleteMetadataConfiguration(s3, bucket));

        // Updates are refused while the journal table is still being created.
        await WaitActive(ctx, s3, bucket);

        var before = (await S3Fidelity.MetadataResult(s3, bucket)).AnnotationTableConfigurationResult;
        Ensure(IsDisabledOnly(before), $"before the enable the annotation table entry reads {S3Fidelity.Repr(before)}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.UpdateAnnotationTable(s3, bucket, "ENABLED"), "the call was expected to be refused but succeeded");
        Ensure(got == NoRole, $"enabling the annotation table without a Role was refused as {S3Fidelity.Repr(got)}");

        var annotation = (await S3Fidelity.MetadataResult(s3, bucket)).AnnotationTableConfigurationResult;
        Ensure(IsDisabledOnly(annotation), $"after the refused enable the annotation table entry reads {S3Fidelity.Repr(annotation)}");

        // Legal neighbour: the same update asking for DISABLED needs no Role and is accepted.
        await S3Fidelity.UpdateAnnotationTable(s3, bucket, "DISABLED");
        var after = await S3Fidelity.MetadataResult(s3, bucket);
        Ensure(
            IsDisabledOnly(after.AnnotationTableConfigurationResult),
            $"after DISABLED without a Role the entry reads {S3Fidelity.Repr(after.AnnotationTableConfigurationResult)}");
        var journal = after.JournalTableConfigurationResult?.TableStatus;
        Ensure(journal == "ACTIVE", $"the annotation updates moved the journal table to {Py.Repr(journal)}");
    }

    /// <summary><c>entry == {"ConfigurationState": "DISABLED"}</c>.</summary>
    private static bool IsDisabledOnly(AnnotationTableConfigurationResult? entry) =>
        entry is not null && entry.ConfigurationState?.Value == "DISABLED" && entry.TableStatus is null && entry.TableArn is null
        && entry.Role is null && entry.TableName is null && entry.Error is null;

    /// <summary>
    /// <c>_wait_active(ctx, s3, bucket, "JournalTableConfigurationResult")</c>: polls until the journal
    /// table is ACTIVE; FAILED or the deadline raises with the last status.
    /// </summary>
    private static async Task WaitActive(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var deadline = Math.Max(30.0, Math.Min(900.0, ctx.TimeLeftSeconds - 120.0));
        var elapsed = FidelityTime.StartNew();
        while (true)
        {
            var section = (await S3Fidelity.MetadataResult(s3, bucket)).JournalTableConfigurationResult;
            var status = section?.TableStatus;
            if (status == "ACTIVE")
            {
                return;
            }

            if (status == "FAILED" || elapsed.Elapsed.TotalSeconds >= deadline)
            {
                throw Fail($"JournalTableConfigurationResult table status is {Py.Repr(status)}: {S3Fidelity.Repr(section?.Error)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
