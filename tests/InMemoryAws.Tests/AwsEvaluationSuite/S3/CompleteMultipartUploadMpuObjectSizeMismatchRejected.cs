// Translated from behavioral/s3/check_complete_multipart_upload_mpu_object_size_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-mpu-object-size-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadMpuObjectSizeMismatchRejected
{
    private const string Check = "complete-multipart-upload-mpu-object-size-mismatch-rejected";

    /// <summary>
    /// CompleteMultipartUpload whose x-amz-mp-object-size is not the parts' total fails 400
    /// InvalidRequest, creates no object and leaves the upload open; the true total completes it.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-mpu-object-size-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var part = S3Fidelity.RepeatText("one-part upload whose declared total is checked\n", 20);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpsz-");
        const string key = "assembled/declared-size.txt";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, part);
        var total = part.Length;

        Task<CompleteMultipartUploadResponse> CompleteDeclaring(long size) => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [S3Fidelity.Part(1, etag)],
            MpuObjectSize = size,
        });

        var got = await S3Fidelity.ClientError(() => CompleteDeclaring(total + 1), "the call succeeded where a refusal was expected");
        Ensure(
            got == ("InvalidRequest", $"The provided 'x-amz-mp-object-size' header value {total + 1} does not match what was computed: {total}"),
            $"completing with a declared size one byte over the {total}-byte total answered {S3Fidelity.Repr(got)}");
        var missing = await S3Fidelity.ClientError(() => s3.GetObjectAsync(bucket, key), "the call succeeded where a refusal was expected");
        Ensure(missing == ("NoSuchKey", "The specified key does not exist."), $"GetObject after the refused completion answered {S3Fidelity.Repr(missing)}");
        var listed = (await S3Fidelity.ListedParts(s3, bucket, key, uploadId)).Select(p => p.PartNumber ?? 0).ToList();
        Ensure(listed.SequenceEqual([1]), $"the upload's parts after the refusal are {Py.Repr(listed)}");

        await CompleteDeclaring(total);
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.AsSpan().SequenceEqual(part), $"the completed object holds {body.Length} bytes, expected {total}");
    }
}
