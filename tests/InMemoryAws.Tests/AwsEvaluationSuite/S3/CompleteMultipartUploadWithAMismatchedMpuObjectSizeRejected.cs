// Translated from behavioral/s3/check_complete_multipart_upload_with_a_mismatched_mpu_object_size_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-with-a-mismatched-mpu-object-size-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadWithAMismatchedMpuObjectSizeRejected
{
    private const string Check = "complete-multipart-upload-with-a-mismatched-mpu-object-size-rejected";

    /// <summary>
    /// CompleteMultipartUpload refuses an MpuObjectSize one byte over the parts' total, creates
    /// no object and keeps the upload open, so the same completion with the true size then succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-with-a-mismatched-mpu-object-size-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var partBytes = S3Fidelity.RepeatText("frame-000|frame-001|frame-002|frame-003|frame-004|frame-005|frame-006\n", 4);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-mpusz-");
        const string key = "media/frames.log";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, partBytes);

        Task<CompleteMultipartUploadResponse> CompleteDeclaring(long size) => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [S3Fidelity.Part(1, etag)],
            MpuObjectSize = size,
        });

        var declared = partBytes.Length + 1;
        (string?, string?) want = ("InvalidRequest", $"The provided 'x-amz-mp-object-size' header value {declared} does not match what was computed: {partBytes.Length}");
        var got = await S3Fidelity.ClientError(() => CompleteDeclaring(declared), "expected the completion to be refused, but it was accepted");
        Ensure(got == want, $"MpuObjectSize one over the parts' total: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr(got)}");
        var head = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        Ensure(head is not null, "the refused completion left an object behind");
        Ensure((int)head.StatusCode == 404, $"HeadObject after the refused completion answered {(int)head.StatusCode}, expected 404");
        var listed = (await S3Fidelity.ListedPartSizes(s3, bucket, key, uploadId)).Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(listed.SequenceEqual([((int?)1, (long?)partBytes.Length)]), $"the upload must stay open with its part: {Py.Repr(listed)}");

        await CompleteDeclaring(partBytes.Length);
        using var obj = await s3.GetObjectAsync(bucket, key);
        var body = await S3Fidelity.ReadBody(obj);
        Ensure(body.AsSpan().SequenceEqual(partBytes), $"completed object holds {body.Length} bytes that differ from the part");
        Ensure(obj.ContentLength == partBytes.Length, $"ContentLength {obj.ContentLength}");
    }
}
