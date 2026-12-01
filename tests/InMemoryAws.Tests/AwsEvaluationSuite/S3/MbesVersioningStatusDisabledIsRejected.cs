// Translated from behavioral/s3/check_mbes_versioning_status_disabled_is_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-versioning-status-disabled-is-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesVersioningStatusDisabledIsRejected
{
    /// <summary>
    /// Status "Disabled" is MalformedXML whether the bucket is Enabled or Suspended: an absolute
    /// enum constraint, not a rule relative to the current state. Suspended, and a return to Enabled
    /// from it, are the only legal transitions and both round-trip.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-versioning-status-disabled-is-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "backup");

        var (code, status, message) = await Error(() => S3Fidelity.PutVersioning(s3, bucket, "Disabled", ctx));
        Ensure((code, status) == ("MalformedXML", 400), $"Status 'Disabled' must be MalformedXML/400; got {Py.Repr(code)}/{status}");
        Ensure(message == MalformedXmlMessage, $"MalformedXML must carry S3's own message; got {Py.Repr(message)}");
        Ensure(await Status(s3, bucket) == VersionStatus.Enabled, "the rejected call must leave versioning Enabled");

        await S3Fidelity.PutVersioning(s3, bucket, "Suspended");
        Ensure(await Status(s3, bucket) == VersionStatus.Suspended, "positive control: Suspended must be accepted");

        var (code2, status2, _) = await Error(() => S3Fidelity.PutVersioning(s3, bucket, "Disabled", ctx));
        Ensure((code2, status2) == ("MalformedXML", 400), $"Status 'Disabled' must still be rejected from Suspended; got {Py.Repr(code2)}/{status2}");
        Ensure(await Status(s3, bucket) == VersionStatus.Suspended, "the rejected call from Suspended must leave versioning Suspended");

        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        Ensure(await Status(s3, bucket) == VersionStatus.Enabled, "Suspended must round-trip back to Enabled");
    }

    private static async Task<VersionStatus> Status(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig.Status;
}
