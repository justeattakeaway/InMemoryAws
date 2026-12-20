// Translated from behavioral/s3/check_upload_part_copy_from_an_unrestored_glacier_source_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-from-an-unrestored-glacier-source-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyFromAnUnrestoredGlacierSourceRejected
{
    private const string Check = "upload-part-copy-from-an-unrestored-glacier-source-rejected";

    /// <summary>
    /// UploadPartCopy from an unrestored GLACIER object is refused with InvalidObjectState and adds
    /// no part, while the same upload copies a STANDARD source and completes to exactly its bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-from-an-unrestored-glacier-source-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-upcglac-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string frozenKey = "src/frozen.bin", liveKey = "src/live.bin", targetKey = "dst/assembled.bin";
        byte[] liveBytes = [.. Enumerable.Repeat("live-source-payload-"u8.ToArray(), 8).SelectMany(b => b)];
        await S3Fidelity.PutArchived(s3, bucket, frozenKey, [.. Enumerable.Repeat("archived-source-payload-"u8.ToArray(), 8).SelectMany(b => b)]);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = liveKey, InputStream = new MemoryStream(liveBytes) });
        var (frozenHead, frozenRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, frozenKey);
        Ensure(
            frozenHead.StorageClass?.Value == "GLACIER" && frozenRestore is null,
            $"archived source reads StorageClass={Py.Repr(frozenHead.StorageClass?.Value)}, Restore={Py.Repr(frozenRestore)}");

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = targetKey })).UploadId;
        ctx.OnCleanup(() => Abort(s3, bucket, targetKey, uploadId));
        CopyPartRequest CopyFrom(string source) => new()
        {
            SourceBucket = bucket,
            SourceKey = source,
            DestinationBucket = bucket,
            DestinationKey = targetKey,
            UploadId = uploadId,
            PartNumber = 1,
        };

        var got = await S3Fidelity.ErrorPair(() => s3.CopyPartAsync(CopyFrom(frozenKey)), "the call was expected to be refused but returned");
        Ensure(
            got == ("InvalidObjectState", "Operation is not valid for the source object's storage class"),
            $"UploadPartCopy from the archived source answered {S3Fidelity.Repr(got)}");
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = targetKey, UploadId = uploadId })).Parts ?? [];
        Ensure(parts.Count == 0, $"the refused copy left {parts.Count} part(s) on the upload");

        var copied = await s3.CopyPartAsync(CopyFrom(liveKey));
        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = targetKey, UploadId = uploadId })).Parts ?? [];
        var pairs = listed.Select(p => (p.PartNumber ?? 0, p.Size ?? 0)).ToList();
        Ensure(pairs.SequenceEqual([(1, (long)liveBytes.Length)]), $"after the STANDARD copy the upload lists {Py.Repr(pairs)}");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = targetKey,
            UploadId = uploadId,
            PartETags = [new PartETag(1, copied.ETag)],
        });
        var body = await S3Fidelity.GetBytes(s3, bucket, targetKey);
        Ensure(body.SequenceEqual(liveBytes), $"assembled object is {body.Length} bytes and differs from the {liveBytes.Length}-byte source");
        var (still, stillRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, frozenKey);
        Ensure(
            still.StorageClass?.Value == "GLACIER" && stillRestore is null,
            $"the refused copy changed the archived source: StorageClass={Py.Repr(still.StorageClass?.Value)}, Restore={Py.Repr(stillRestore)}");
    }

    private static async Task Abort(AmazonS3Client s3, string bucket, string key, string uploadId)
    {
        try
        {
            await s3.AbortMultipartUploadAsync(bucket, key, uploadId);
        }
        catch (AmazonS3Exception e) when (e.ErrorCode is "NoSuchUpload" or "NoSuchBucket")
        {
        }
    }
}
