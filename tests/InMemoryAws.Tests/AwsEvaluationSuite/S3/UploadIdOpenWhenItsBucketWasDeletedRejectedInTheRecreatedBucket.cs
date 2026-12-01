// Translated from behavioral/s3/check_upload_id_open_when_its_bucket_was_deleted_rejected_in_the_recreated_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-id-open-when-its-bucket-was-deleted-rejected-in-the-recreated-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadIdOpenWhenItsBucketWasDeletedRejectedInTheRecreatedBucket
{
    private const string Key = "archive/blob.bin";

    /// <summary>
    /// DeleteBucket discards a multipart upload still in progress: once the name is re-created, a
    /// part sent under the old upload id is refused NoSuchUpload while a new upload completes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/mpuoverview.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-id-open-when-its-bucket-was-deleted-rejected-in-the-recreated-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var name = FidelityContext.UniqueName("sim2real-mpureuse-");
        var part = S3Fidelity.Repeat('m', 5 * 1024 * 1024); // the minimum size of a non-final part

        await OpenBucket(ctx, s3, name);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        var oldId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = name, Key = Key })).UploadId;
        await UploadPart(s3, name, oldId, 1, part);
        var parts = await S3Fidelity.PartNumbers(s3, name, Key, oldId);
        Ensure(Py.Equal(parts, new[] { 1 }), $"the open upload lists parts {Py.Repr(parts)}");

        await s3.DeleteBucketAsync(name);
        Ensure(await S3Fidelity.HeadBucketStatus(s3, name) == 404, "the deleted bucket still answered HeadBucket");

        // The name is released at once here, so the first CreateBucket succeeds (it never answers OperationAborted).
        await OpenBucket(ctx, s3, name);

        var pending = (await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = name })).MultipartUploads ?? [];
        Ensure(pending.Count == 0, $"the re-created bucket lists {pending.Count} in-progress upload(s)");

        var got = await S3Fidelity.ErrorPair(() => UploadPart(s3, name, oldId, 2, "tail"u8.ToArray()), "the call succeeded");
        Ensure(
            got == ("NoSuchUpload", "The specified upload does not exist. The upload ID may be invalid, or the upload may have been aborted or completed."),
            $"UploadPart under the discarded upload id gave {S3Fidelity.Repr(got)}");

        var newId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = name, Key = Key })).UploadId;
        var etag = (await UploadPart(s3, name, newId, 1, "tail"u8.ToArray())).ETag;
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = name,
            Key = Key,
            UploadId = newId,
            PartETags = [new PartETag(1, etag)],
        });
        var body = await S3Fidelity.GetBytes(s3, name, Key);
        Ensure(body.AsSpan().SequenceEqual("tail"u8), $"the new upload's object holds {body.Length} bytes, expected 4");
    }

    /// <summary><c>_open_bucket(ctx, s3, name)</c>: CreateBucket in the run's region, then tag it.</summary>
    private static async Task OpenBucket(FidelityContext ctx, IAmazonS3 s3, string name)
    {
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = "upload-after-reuse" }] });
    }

    private static Task<UploadPartResponse> UploadPart(IAmazonS3 s3, string bucket, string uploadId, int number, byte[] body) =>
        s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = Key,
            UploadId = uploadId,
            PartNumber = number,
            InputStream = new MemoryStream(body),
        });
}
