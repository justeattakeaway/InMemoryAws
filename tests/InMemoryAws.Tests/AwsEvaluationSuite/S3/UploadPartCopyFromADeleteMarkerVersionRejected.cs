// Translated from behavioral/s3/check_upload_part_copy_from_a_delete_marker_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-from-a-delete-marker-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyFromADeleteMarkerVersionRejected
{
    private const string Check = "upload-part-copy-from-a-delete-marker-version-rejected";
    private static readonly byte[] FirstVersion = "policy-draft revision=1 approver=pending\n"u8.ToArray();
    private static readonly (string, string) MarkerSource = (
        "InvalidRequest",
        "The source of a copy request may not specifically refer to a delete marker by version id.");

    /// <summary>
    /// UploadPartCopy refuses a copy source that names a delete marker by version id and adds no
    /// part, while the earlier object version named the same way is copied byte for byte.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-from-a-delete-marker-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-upcdm-");
        await S3Fidelity.EnableVersioning(s3, bucket);

        const string src = "drafts/policy.txt";
        var first = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = src, InputStream = new MemoryStream(FirstVersion) })).VersionId;
        var removed = await s3.DeleteObjectAsync(bucket, src);
        Ensure(removed.DeleteMarker == "true", $"a versioned delete must mint a marker: DeleteMarker={Py.Repr(removed.DeleteMarker)}");
        var marker = removed.VersionId;

        const string dest = "archive/policy.txt";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, dest)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, dest, uploadId));

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CopyPart(s3, bucket, dest, uploadId, 1, src, r => r.SourceVersionId = marker),
            "expected the copy to be refused, but it was accepted");
        Ensure(got == MarkerSource, $"copy source naming the delete marker: expected {Py.Repr(MarkerSource)}, got {Py.Repr(got)}");
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = dest, UploadId = uploadId })).Parts ?? [];
        Ensure(parts.Count == 0, $"the refused copy must add no part, ListParts shows {Py.Repr(parts.Select(p => p.PartNumber).ToList())}");

        var copied = await S3Fidelity.CopyPart(s3, bucket, dest, uploadId, 1, src, r => r.SourceVersionId = first);
        Ensure(copied.CopySourceVersionId == first, $"CopySourceVersionId {Py.Repr(copied.CopySourceVersionId)} does not name the copied version");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = dest, UploadId = uploadId, PartETags = [S3Fidelity.Part(1, copied.ETag)] });
        using var read = await s3.GetObjectAsync(bucket, dest);
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.AsSpan().SequenceEqual(FirstVersion), $"object copied from the first version holds {Py.Repr(body)}");
    }
}
