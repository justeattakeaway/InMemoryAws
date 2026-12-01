// Translated from behavioral/s3/check_versionless_delete_object_tagging_behind_a_delete_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versionless-delete-object-tagging-behind-a-delete-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionlessDeleteObjectTaggingBehindADeleteMarkerRejected
{
    private const string Check = "versionless-delete-object-tagging-behind-a-delete-marker-rejected";

    /// <summary>
    /// With no version id, DeleteObjectTagging acts on the current version; when that is a delete
    /// marker it is refused and the older data version keeps its tags until the marker is removed.
    /// </summary>
    [Test]
    [DisplayName("s3.versionless-delete-object-tagging-behind-a-delete-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-vdtdm-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);

        const string key = "renders/frame-0042.exr";
        var original = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            ContentBody = "EXR frame 42",
            TagSet = [new Tag { Key = "stage", Value = "final" }, new Tag { Key = "owner", Value = "lighting" }],
        });
        var keptVersion = original.VersionId;
        var marker = await s3.DeleteObjectAsync(bucket, key);
        Ensure(marker.DeleteMarker == "true", $"the versionless delete returned DeleteMarker={Py.Repr(marker.DeleteMarker)}");

        var error = await S3Fidelity.ExpectError(
            () => s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = key }),
            "a versionless tag removal behind a delete marker succeeded");
        Ensure(
            (error.Code, error.Message) == ("MethodNotAllowed", "The specified method is not allowed against this resource."),
            $"a versionless DeleteObjectTagging behind a delete marker gave {Py.Repr(error.Code)}: {Py.Repr(error.Message)}");
        Ensure((int)error.StatusCode == 405, $"the refusal came back with HTTP status {(int)error.StatusCode}, not 405");
        (string, string)[] tagged = [("owner", "lighting"), ("stage", "final")];
        var afterRefusal = await TagsOf(s3, bucket, key, keptVersion);
        Ensure(afterRefusal.SequenceEqual(tagged), $"the data version's tags after the refusal: {Py.Repr(afterRefusal)}");

        // Removing the marker makes the data version current again; the identical call then succeeds.
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, VersionId = marker.VersionId });
        var reply = await s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = key });
        Ensure(reply.VersionId == keptVersion, $"the versionless removal reported version {Py.Repr(reply.VersionId)}, not the current one");
        var afterRestore = await TagsOf(s3, bucket, key, keptVersion);
        Ensure(afterRestore.Count == 0, $"after the marker was gone the tags still read {Py.Repr(afterRestore)}");
    }

    private static async Task<List<(string Key, string Value)>> TagsOf(IAmazonS3 s3, string bucket, string key, string version)
    {
        var rows = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key, VersionId = version })).Tagging;
        return [.. S3Fidelity.TagPairs(rows).OrderBy(t => t.Key, StringComparer.Ordinal).ThenBy(t => t.Value, StringComparer.Ordinal)];
    }
}
