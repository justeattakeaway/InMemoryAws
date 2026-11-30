// Translated from behavioral/s3/check_copy_object_from_a_noncurrent_version_carries_that_versions_annotations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-from-a-noncurrent-version-carries-that-versions-annotations</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectFromANoncurrentVersionCarriesThatVersionsAnnotations
{
    private const string Check = "copy-object-from-a-noncurrent-version-carries-that-versions-annotations";
    private const string Key = "contracts/msa.txt";

    /// <summary>
    /// CopyObject from a noncurrent version copies that version's bytes and annotations, not the
    /// current version's, so annotations travel with the version a copy names.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-from-a-noncurrent-version-carries-that-versions-annotations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annver-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = bucket,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });

        var v1 = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "terms, first draft" })).VersionId;
        Ensure(!string.IsNullOrEmpty(v1) && v1 != "null", $"a write to a versioned bucket returned version id {Py.Repr(v1)}");
        await S3Fidelity.PutAnnotation(s3, bucket, Key, "stage", "draft"u8.ToArray(), versionId: v1);
        var v2 = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "terms, signed" })).VersionId;
        Ensure(!string.IsNullOrEmpty(v2) && v2 != "null", $"an overwrite in a versioned bucket returned version id {Py.Repr(v2)}");
        Ensure(v2 != v1, $"the overwrite reused version id {Py.Repr(v1)}");
        await S3Fidelity.PutAnnotation(s3, bucket, Key, "stage", "signed"u8.ToArray());

        // Control: a copy of the current version carries the current version's annotation.
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = Key, DestinationBucket = bucket, DestinationKey = "copies/current.txt" });
        var current = await Stage(s3, bucket, "copies/current.txt");
        Ensure(current.SequenceEqual("signed"u8.ToArray()), $"a copy of the current version carried stage {Py.Repr(current)}");

        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket, SourceKey = Key, SourceVersionId = v1, DestinationBucket = bucket, DestinationKey = "copies/draft.txt",
        });
        var body = await S3Fidelity.GetBytes(s3, bucket, "copies/draft.txt");
        Ensure(body.SequenceEqual("terms, first draft"u8.ToArray()), $"the copy of the first version holds {Py.Repr(body)}");
        var draft = await Stage(s3, bucket, "copies/draft.txt");
        Ensure(draft.SequenceEqual("draft"u8.ToArray()), $"a copy of the noncurrent version carried stage {Py.Repr(draft)}");

        // Both source versions keep their own annotation.
        var (old, _) = await S3Fidelity.ReadAnnotation(s3, bucket, Key, "stage", versionId: v1);
        Ensure(old.SequenceEqual("draft"u8.ToArray()), "the first version's annotation changed");
        Ensure((await Stage(s3, bucket, Key)).SequenceEqual("signed"u8.ToArray()), "the current version's annotation changed");
    }

    private static Task<byte[]> Stage(IAmazonS3 s3, string bucket, string key) => S3Fidelity.AnnotationPayload(s3, bucket, key, "stage");
}
