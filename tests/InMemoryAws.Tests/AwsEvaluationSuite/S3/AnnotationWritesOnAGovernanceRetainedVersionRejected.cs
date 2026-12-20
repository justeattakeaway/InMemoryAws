// Translated from behavioral/s3/check_annotation_writes_on_a_governance_retained_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-writes-on-a-governance-retained-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationWritesOnAGovernanceRetainedVersionRejected
{
    private const string Check = "annotation-writes-on-a-governance-retained-version-rejected";
    private const string Key = "records/claim-2291.txt";
    private const string LockedMessage = "Access Denied because object protected by object lock retention.";

    private static async Task<List<string>> AnnotationNames(IAmazonS3 s3, string bucket, string version) =>
        await S3Fidelity.SortedAnnotationNames(s3, bucket, Key, version);

    /// <summary>
    /// While a version is under GOVERNANCE retention, adding or deleting an annotation is refused
    /// with AccessDenied and leaves its annotations readable and unchanged; once the retention is
    /// lifted the same writes succeed.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-writes-on-a-governance-retained-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annlock-", objectLockEnabled: true);
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var version = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            ContentBody = "claim body",
            ChecksumAlgorithm = ChecksumAlgorithm.SHA256,
        })).VersionId;
        Ensure(
            !string.IsNullOrEmpty(version) && version != "null",
            $"PutObject on an Object Lock bucket returned VersionId {Py.Repr(version)}, expected a non-empty id other than 'null'");
        await S3Fidelity.PutAnnotation(s3, bucket, Key, "classification", "confidential"u8.ToArray(), versionId: version);

        var now = FidelityTime.UtcNow.UtcDateTime;
        var until = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)) + TimeSpan.FromDays(1);
        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = version,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
        });
        var mode = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = Key, VersionId = version })).Retention.Mode;
        Ensure(mode == ObjectLockRetentionMode.Governance, $"the version's retention mode reads {Py.Repr(mode?.Value)}, set GOVERNANCE");

        Task AddReviewer() => S3Fidelity.PutAnnotation(s3, bucket, Key, "reviewer", "auditor-7"u8.ToArray(), versionId: version);
        Task DropClassification() => s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = version,
            AnnotationName = "classification",
        });

        var putRefusal = await S3Fidelity.ErrorPair(AddReviewer, "expected a refusal, but the call succeeded");
        Ensure(putRefusal == ("AccessDenied", LockedMessage), $"PutObjectAnnotation on a retained version answered {S3Fidelity.Repr(putRefusal)}");
        var deleteRefusal = await S3Fidelity.ErrorPair(DropClassification, "expected a refusal, but the call succeeded");
        Ensure(deleteRefusal == ("AccessDenied", LockedMessage), $"DeleteObjectAnnotation on a retained version answered {S3Fidelity.Repr(deleteRefusal)}");

        var names = await AnnotationNames(s3, bucket, version);
        Ensure(names.SequenceEqual(["classification"]), $"annotations on the retained version are {Py.Repr(names)}");
        var kept = (await S3Fidelity.ReadAnnotation(s3, bucket, Key, "classification", versionId: version)).Payload;
        Ensure(kept.SequenceEqual("confidential"u8.ToArray()), $"the annotation written before the lock reads {Py.Repr(kept)}");

        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = version,
            Retention = new ObjectLockRetention(),
            BypassGovernanceRetention = true,
        });
        await AddReviewer();
        await DropClassification();
        names = await AnnotationNames(s3, bucket, version);
        Ensure(names.SequenceEqual(["reviewer"]), $"after the retention was lifted the annotations are {Py.Repr(names)}");
        var reviewer = (await S3Fidelity.ReadAnnotation(s3, bucket, Key, "reviewer", versionId: version)).Payload;
        Ensure(reviewer.SequenceEqual("auditor-7"u8.ToArray()), $"the annotation added after the lift reads {Py.Repr(reviewer)}");
    }
}
