// Translated from behavioral/s3/check_copy_object_onto_itself_changing_only_the_annotation_directive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-onto-itself-changing-only-the-annotation-directive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectOntoItselfChangingOnlyTheAnnotationDirectiveRejected
{
    private const string Check = "copy-object-onto-itself-changing-only-the-annotation-directive-rejected";
    private const string SelfCopy =
        "This copy request is illegal because it is trying to copy an object to itself without changing"
        + " the object's metadata, storage class, website redirect location or encryption attributes.";

    /// <summary>
    /// A copy of an object onto itself whose only change is AnnotationDirective EXCLUDE is refused
    /// and leaves the version and its annotation in place; replacing the metadata makes it legal.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-onto-itself-changing-only-the-annotation-directive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-selfcpy-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = bucket,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });

        const string key = "notes/memo.txt";
        var put = new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "memo body" };
        put.Metadata["owner"] = "ops";
        var first = (await s3.PutObjectAsync(put)).VersionId;
        await S3Fidelity.PutAnnotation(s3, bucket, key, "review", "approved"u8.ToArray());

        var got = await S3Fidelity.RefusalWithStatus(
            () => s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket, SourceKey = key, DestinationBucket = bucket, DestinationKey = key,
                AnnotationDirective = AnnotationDirective.EXCLUDE,
            }),
            "S3 accepted a request it should refuse");
        Ensure(
            (got.Status, got.Code, got.Message) == (400, "InvalidRequest", SelfCopy),
            $"a self-copy changing only the annotation directive answered ({got.Status}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)})");
        var versions = await Versions(s3, bucket, key);
        Ensure(versions.SequenceEqual([first]), $"the refused self-copy left {versions.Count} versions, not 1");
        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["review"]), $"after the refused self-copy the object lists annotations {Py.Repr(names)}");

        // Legal neighbour: the same self-copy with replaced metadata writes a new version.
        var legal = new CopyObjectRequest
        {
            SourceBucket = bucket, SourceKey = key, DestinationBucket = bucket, DestinationKey = key,
            AnnotationDirective = AnnotationDirective.EXCLUDE,
            MetadataDirective = S3MetadataDirective.REPLACE,
        };
        legal.Metadata["owner"] = "finance";
        var second = (await s3.CopyObjectAsync(legal)).VersionId;
        Ensure(second != first, "the legal self-copy did not mint a new version id");
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        var metadata = S3Fidelity.UserMetadata(head.Metadata);
        Ensure(Py.Equal(metadata, new Dictionary<string, string> { ["owner"] = "finance" }), $"the new version's metadata is {Py.Repr(metadata)}");
        names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.Count == 0, $"the EXCLUDE self-copy carries annotations {Py.Repr(names)}");
        var old = await S3Fidelity.SortedAnnotationNames(s3, bucket, key, versionId: first);
        Ensure(old.SequenceEqual(["review"]), $"the replaced version's annotations became {Py.Repr(old)}");
    }

    /// <summary><c>_versions(s3, bucket, key)</c>: the key's version ids, newest first.</summary>
    private static async Task<List<string>> Versions(IAmazonS3 s3, string bucket, string key)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        return [.. (listing.Versions ?? []).Where(v => v.Key == key && v.IsDeleteMarker != true).Select(v => v.VersionId)];
    }
}
