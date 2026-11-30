// Translated from behavioral/s3/check_object_tag_set_changes_keep_annotations_on_the_same_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-tag-set-changes-keep-annotations-on-the-same-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectTagSetChangesKeepAnnotationsOnTheSameVersion
{
    private const string Check = "object-tag-set-changes-keep-annotations-on-the-same-version";

    /// <summary>
    /// Replacing and deleting an object's tag set mints no new version, keeps its ETag, and leaves the
    /// annotations on that version readable with their payloads.
    /// </summary>
    [Test]
    [DisplayName("s3.object-tag-set-changes-keep-annotations-on-the-same-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-tagann-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");

        const string key = "invoices/2048.txt";
        var written = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "invoice 2048: paid" });
        var (version, etag) = (written.VersionId, written.ETag);
        await S3Fidelity.PutAnnotation(s3, bucket, key, "ledger", "posted to batch 7"u8.ToArray());

        var tagged = await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [new Tag { Key = "status", Value = "settled" }, new Tag { Key = "region", Value = "west" }] },
        });
        Ensure(tagged.VersionId == version, "PutObjectTagging answered a different version than the one written");
        var read = await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key });
        var gotTags = (read.Tagging ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            gotTags.Count == 2 && gotTags.GetValueOrDefault("status") == "settled" && gotTags.GetValueOrDefault("region") == "west",
            $"the tag set read back {Py.Repr(gotTags)}");

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [new Tag { Key = "status", Value = "archived" }] },
        });
        await s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = key });
        var cleared = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [];
        Ensure(cleared.Count == 0, $"after DeleteObjectTagging the tag set is {Py.Repr(cleared.Select(t => new Dictionary<string, object?> { ["Key"] = t.Key, ["Value"] = t.Value }).ToList())}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key });
        Ensure(head.ETag == etag, "the tag set changes altered the object's ETag");
        Ensure(head.VersionId == version, "the current version is no longer the one written");
        var versions = await Versions(s3, bucket, key);
        Ensure(versions.SequenceEqual([version]), $"the key holds {versions.Count} versions after tag set changes, not 1");

        var listed = (await S3Fidelity.ListAnnotations(s3, bucket, key)).Annotations ?? [];
        Ensure(
            listed.Select(a => a.AnnotationName).SequenceEqual(["ledger"]),
            $"after the tag set changes the object lists annotations {Py.Repr(listed.Select(a => a.AnnotationName).ToList())}");
        var payload = await S3Fidelity.AnnotationPayload(s3, bucket, key, "ledger");
        Ensure(payload.SequenceEqual("posted to batch 7"u8.ToArray()), "the annotation payload changed across tag set changes");
    }

    /// <summary><c>_versions(s3, bucket, key)</c>: the ids of the key's versions, delete markers left out.</summary>
    private static async Task<List<string>> Versions(Amazon.S3.IAmazonS3 s3, string bucket, string key)
    {
        var ids = new List<string>();
        var request = new ListVersionsRequest { BucketName = bucket, Prefix = key };
        ListVersionsResponse page;
        do
        {
            page = await s3.ListVersionsAsync(request);
            ids.AddRange((page.Versions ?? []).Where(v => v.IsDeleteMarker != true && v.Key == key).Select(v => v.VersionId));
            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }
        while (page.IsTruncated == true);
        return ids;
    }
}
