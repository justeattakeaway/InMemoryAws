// Translated from behavioral/s3/check_get_part_serves_the_part_behind_a_delete_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-serves-the-part-behind-a-delete-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartServesThePartBehindADeleteMarker
{
    private const string Check = "get-part-serves-the-part-behind-a-delete-marker";
    private const string Key = "exports/region-west/summary.json";

    /// <summary>
    /// A delete marker hides the key from GetObject, yet GetPart still serves the completed
    /// upload's part and its range from the version beneath the marker.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-serves-the-part-behind-a-delete-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3VersionedUploads.NewBucket(ctx, "sim2real-behav-gpdm-", Check);

        var data = "{\"region\": \"west\", \"orders\": 1842, \"returns\": 37, \"late\": 5, \"window\": \"weekly\"}\n"u8.ToArray();
        var uploadId = S3VersionedUploads.OpaqueId(
            (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key })).UploadId, "CreateMultipartUpload UploadId");
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 1, data);
        var built = S3VersionedUploads.OpaqueId(
            (await S3Fidelity.Complete(s3, bucket, Key, uploadId, S3Fidelity.Part(1, etag))).VersionId, "the completed upload's VersionId");

        var marker = await s3.DeleteObjectAsync(bucket, Key);
        Ensure(marker.DeleteMarker == "true", $"DeleteObject answered DeleteMarker={Py.Repr(marker.DeleteMarker)}");
        var markerId = S3VersionedUploads.OpaqueId(marker.VersionId, "the delete marker's VersionId");
        Ensure(markerId != built, "the delete marker reported the same VersionId as the upload");
        var refusal = await S3Fidelity.RefusalWithStatus(() => s3.GetObjectAsync(bucket, Key), "expected a refusal, got an object");
        Ensure(
            refusal == ("NoSuchKey", "The specified key does not exist.", 404),
            $"GetObject behind the delete marker answered {S3Fidelity.Repr(refusal)}");

        var (whole, wholeBody) = await S3Fidelity.GetPart(s3, bucket, Key, uploadId, 1);
        Ensure(wholeBody.SequenceEqual(data), "GetPart behind the delete marker read back other bytes");
        Ensure(whole.VersionId == built, $"GetPart behind the delete marker named version {Py.Repr(whole.VersionId)}, upload built {Py.Repr(built)}");

        var (ranged, rangedBody) = await S3Fidelity.GetPart(s3, bucket, Key, uploadId, 1, "bytes=-12");
        Ensure(rangedBody.SequenceEqual(data[^12..]), "the suffix range behind the delete marker read other bytes");
        Ensure(
            ranged.ContentRange == $"bytes {data.Length - 12}-{data.Length - 1}/{data.Length}",
            $"the suffix range came with ContentRange {Py.Repr(ranged.ContentRange)}");
    }
}
