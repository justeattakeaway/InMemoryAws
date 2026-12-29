// Translated from behavioral/s3/check_complete_multipart_if_none_match_after_a_mid_upload_delete_marker_conflict_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-if-none-match-after-a-mid-upload-delete-marker-conflict-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartIfNoneMatchAfterAMidUploadDeleteMarkerConflictRejected
{
    private const string Check = "complete-multipart-if-none-match-after-a-mid-upload-delete-marker-conflict-rejected";
    private const string Conflict = "The conditional request cannot succeed due to a conflicting operation against this resource.";

    /// <summary><c>_version_id(value, what)</c>: the value once it has the documented form: URL-ready, at most 1024 bytes.</summary>
    private static string VersionId(string? value, string what)
    {
        Ensure(
            S3VersionedBatchDeletes.FullMatch("[!-~]{1,1024}", value),
            $"{what} version id {Py.Repr(value)} is not a URL-ready string of 1 to 1024 bytes");
        Ensure(value != "null", $"{what} version id is 'null' in a versioning-enabled bucket");
        return value!;
    }

    /// <summary><c>_upload_one_part(ctx, s3, bucket, key, data)</c>: initiates an upload of the key and sends <paramref name="data"/> as part 1.</summary>
    private static async Task<(string UploadId, PartETag Part)> UploadOnePart(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, byte[] data)
    {
        var uploadId = await S3Fidelity.StartUpload(ctx, s3, bucket, key);
        Ensure(!string.IsNullOrEmpty(uploadId), $"upload id {Py.Repr(uploadId)}");
        return (uploadId, S3Fidelity.Part(1, await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, data)));
    }

    private static Task<CompleteMultipartUploadResponse> CompleteIfAbsent(IAmazonS3 s3, string bucket, string key, (string UploadId, PartETag Part) upload) =>
        s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = upload.UploadId,
            PartETags = [upload.Part],
            IfNoneMatch = "*",
        });

    /// <summary>
    /// In a versioned bucket a delete marker placed on the key while its upload is open makes the
    /// If-None-Match completion fail 409 ConditionalRequestConflict and add no version; a marker
    /// placed before the upload began does not.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-writes.html
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-if-none-match-after-a-mid-upload-delete-marker-conflict-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpu-marker-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        var state = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(state == "Enabled", $"bucket versioning reads {Py.Repr(state)}, expected 'Enabled'");
        await S3VersionedBatchDeletes.AwaitVersioning(
            s3, bucket, attempt => Math.Min(2.0, 0.5 * (attempt + 1)), last => $"writes still get version id {Py.Repr(last)} after versioning was enabled");

        // Control: the marker exists before the upload starts, so the completion has no conflict.
        const string before = "photos/before.jpg";
        await S3BucketCompare.Put(s3, bucket, before, "first shot"u8.ToArray());
        await s3.DeleteObjectAsync(bucket, before);
        var beforeUpload = await UploadOnePart(ctx, s3, bucket, before, "second shot"u8.ToArray());
        var ok = await CompleteIfAbsent(s3, bucket, before, beforeUpload);
        Ensure((int)ok.HttpStatusCode == 200, $"control completion: HTTP {(int)ok.HttpStatusCode}");
        var controlVersion = VersionId(ok.VersionId, "the control completion's");
        using var current = await s3.GetObjectAsync(bucket, before);
        Ensure((await S3Fidelity.ReadBody(current)).AsSpan().SequenceEqual("second shot"u8), "the control key does not hold its upload");
        Ensure(current.VersionId == controlVersion, "the control key's current version is not the one the completion created");

        const string key = "photos/during.jpg";
        var original = VersionId((await S3BucketCompare.Put(s3, bucket, key, "first shot"u8.ToArray())).VersionId, "the original");
        var upload = await UploadOnePart(ctx, s3, bucket, key, "second shot"u8.ToArray());
        var marker = await s3.DeleteObjectAsync(bucket, key);
        Ensure(marker.DeleteMarker == "true", $"the delete created no marker: {Py.Repr(marker.DeleteMarker)}");
        var markerId = VersionId(marker.VersionId, "the delete marker's");
        Ensure(markerId != original, "the delete marker reports the original version's id");

        var got = await S3Fidelity.RefusalWithStatus(() => CompleteIfAbsent(s3, bucket, key, upload), "the call was accepted, expected a refusal");
        Ensure(
            got == ("ConditionalRequestConflict", Conflict, 409),
            $"completing after a mid-upload delete marker answered {S3Fidelity.Repr(got)}");

        var history = await S3ObjVerEstate.AllVersions(s3, bucket, key);
        var versions = history.Versions.Where(v => v.Key == key).Select(v => v.VersionId).ToList();
        var markers = history.Markers.Where(m => m.Key == key).Select(m => m.VersionId).ToList();
        Ensure(versions.SequenceEqual([original]), $"the key has {versions.Count} version(s) after the refusal, expected only the original");
        Ensure(markers.SequenceEqual([markerId]), $"the key has {markers.Count} delete marker(s), expected 1");
        using var keptAnswer = await S3Fidelity.GetObject(s3, bucket, key, r => r.VersionId = original);
        var kept = await S3Fidelity.ReadBody(keptAnswer);
        Ensure(kept.AsSpan().SequenceEqual("first shot"u8), $"the original version now holds {Py.Repr(kept)}");
    }
}
