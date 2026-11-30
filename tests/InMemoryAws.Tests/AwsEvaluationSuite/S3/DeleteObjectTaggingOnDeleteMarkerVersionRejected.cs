// Translated from behavioral/s3/check_delete_object_tagging_on_delete_marker_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-object-tagging-on-delete-marker-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectTaggingOnDeleteMarkerVersionRejected
{
    private const string Check = "delete-object-tagging-on-delete-marker-version-rejected";
    private const string Key = "invoices/march.json";

    /// <summary>
    /// DeleteObjectTagging addressed to a delete marker's version is refused as a method a
    /// delete marker does not allow; the noncurrent version keeps its tags until it is addressed.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/DeleteMarker.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-object-tagging-on-delete-marker-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dmtag-");
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        var version = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            ContentBody = "{\"total\": 42}",
            TagSet = [new Tag { Key = "retention-class", Value = "audit" }],
        })).VersionId;
        var marker = await s3.DeleteObjectAsync(bucket, Key);
        Ensure(marker.DeleteMarker == "true", $"a versioned delete answered DeleteMarker={Py.Repr(marker.DeleteMarker)}");
        var markerId = marker.VersionId;
        Ensure(markerId != version, "the delete marker reused the object's version id");

        var error = await S3Fidelity.ExpectError(
            () => s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = Key, VersionId = markerId }),
            "the tag delete was expected to be refused but succeeded");
        Ensure((error.Code, error.Message) == ("MethodNotAllowed", "The specified method is not allowed against this resource."),
            $"deleting the tags of a delete marker version answered {S3Fidelity.Repr((error.Code, error.Message))}");
        Ensure((int)error.StatusCode == 405, $"the refused tag delete answered HTTP {(int)error.StatusCode}, expected 405");

        var kept = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = Key, VersionId = version })).Tagging;
        Ensure(S3Fidelity.TagsAre(kept, ("retention-class", "audit")), $"the noncurrent version's tags became {S3Fidelity.TagRepr(kept)}");
        var cleared = await s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = Key, VersionId = version });
        Ensure(cleared.VersionId == version, $"the accepted tag delete named a different version (same: {(cleared.VersionId == version ? "True" : "False")})");
        var after = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = Key, VersionId = version })).Tagging;
        Ensure((after ?? []).Count == 0, $"the addressed version still carries {S3Fidelity.TagRepr(after)}");
    }
}
