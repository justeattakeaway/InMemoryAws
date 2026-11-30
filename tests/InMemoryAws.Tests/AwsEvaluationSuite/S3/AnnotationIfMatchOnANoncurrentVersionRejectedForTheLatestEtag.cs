// Translated from behavioral/s3/check_annotation_if_match_on_a_noncurrent_version_rejected_for_the_latest_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-if-match-on-a-noncurrent-version-rejected-for-the-latest-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationIfMatchOnANoncurrentVersionRejectedForTheLatestEtag
{
    private static readonly (string? Code, string? Message) Precondition = ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold");
    private static readonly (string? Code, string? Message) Missing = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// With VersionId naming an older version, ObjectIfMatch must equal that version's ETag: the
    /// latest version's ETag is refused on Put and Delete, and the older version's ETag is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-if-match-on-a-noncurrent-version-rejected-for-the-latest-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annver-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = bucket,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });

        const string key = "manuscripts/chapter-03.md";
        var older = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "# Chapter 3\nfirst draft" });
        var newer = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "# Chapter 3\nsecond draft, edited" });
        Ensure(older.ETag != newer.ETag, $"two different bodies share the ETag {Py.Repr(older.ETag)}");
        Ensure(older.VersionId != newer.VersionId, "two writes to a versioned bucket returned one VersionId");

        const string name = "editor-notes";
        var payload = "tighten the opening"u8.ToArray();
        var refused = await S3Fidelity.ErrorPair(() => S3Fidelity.PutAnnotation(s3, bucket, key, name, payload, versionId: older.VersionId, objectIfMatch: newer.ETag),
            "the call was expected to be refused but succeeded");
        Ensure(refused == Precondition, $"Put on the older version with the latest ETag gave {S3Fidelity.Repr(refused)}");
        var listed = await s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = key, VersionId = older.VersionId });
        Ensure(
            (listed.Annotations ?? []).Count == 0 && listed.AnnotationCount == 0,
            $"the refused Put left annotations on the older version: {Py.Repr(S3Fidelity.AnnotationNames(listed))}");

        await S3Fidelity.PutAnnotation(s3, bucket, key, name, payload, versionId: older.VersionId, objectIfMatch: older.ETag);
        var (body, _) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, versionId: older.VersionId);
        Ensure(body.SequenceEqual(payload), $"the older version's annotation reads back as {Py.Repr(body)}");
        var onLatest = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, name), "the call was expected to be refused but succeeded");
        Ensure(onLatest == Missing, $"the latest version should carry no {Py.Repr(name)}; reading it gave {S3Fidelity.Repr(onLatest)}");

        var refusedDelete = await S3Fidelity.ErrorPair(
            () => s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest
            {
                BucketName = bucket, Key = key, VersionId = older.VersionId, AnnotationName = name, ObjectIfMatch = newer.ETag,
            }),
            "the call was expected to be refused but succeeded");
        Ensure(refusedDelete == Precondition, $"Delete on the older version with the latest ETag gave {S3Fidelity.Repr(refusedDelete)}");
        var (keptBody, _) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, versionId: older.VersionId);
        Ensure(keptBody.SequenceEqual(payload), $"the refused Delete changed the annotation to {Py.Repr(keptBody)}");

        await s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest
        {
            BucketName = bucket, Key = key, VersionId = older.VersionId, AnnotationName = name, ObjectIfMatch = older.ETag,
        });
        var gone = await S3Fidelity.ErrorPair(() => S3Fidelity.ReadAnnotation(s3, bucket, key, name, versionId: older.VersionId), "the call was expected to be refused but succeeded");
        Ensure(gone == Missing, $"after a Delete with the older version's ETag, reading it gave {S3Fidelity.Repr(gone)}");
    }
}
