// Translated from behavioral/s3/check_delete_bucket_holding_only_an_open_multipart_upload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-bucket-holding-only-an-open-multipart-upload</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteBucketHoldingOnlyAnOpenMultipartUpload
{
    private const string Check = "delete-bucket-holding-only-an-open-multipart-upload";

    /// <summary><c>('ok', None)</c> when <paramref name="call"/> succeeds, else <c>(Code, Message)</c>.</summary>
    private static async Task<(string? Code, string? Message)> Outcome(Func<Task> call) =>
        await FidelityContext.CaptureError(call) is { } error ? (error.Code, error.Message) : ("ok", null);

    /// <summary>Every open upload id in the bucket, across all pages.</summary>
    private static async Task<List<string>> Uploads(IAmazonS3 s3, string bucket) =>
        [.. (await S3Fidelity.OpenUploads(s3, bucket)).Keys];

    private static async Task<string> NewBucket(FidelityContext ctx, IAmazonS3 s3)
    {
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpdel-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        return bucket;
    }

    /// <summary>
    /// A general purpose bucket whose only content is an open multipart upload is deleted, upload
    /// and all, while a twin holding one written object is refused BucketNotEmpty.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-bucket-holding-only-an-open-multipart-upload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx, s3);
        var twin = await NewBucket(ctx, s3);

        const string key = "staging/large.bin";
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        await S3Fidelity.UploadPartETag(s3, bucket, key, upload, 1, [.. Enumerable.Repeat((byte)'p', 1024)]);
        var uploads = await Uploads(s3, bucket);
        Ensure(
            uploads.SequenceEqual([upload]),
            $"the bucket must hold exactly the one open upload before the delete, got {uploads.Count} upload(s)");
        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).KeyCount;
        Ensure(listed == 0, $"an open upload is not an object; ListObjectsV2 counted {Py.Repr(listed)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = twin, Key = key, ContentBody = "written" });
        var refused = await Outcome(() => s3.DeleteBucketAsync(twin));
        Ensure(
            refused == ("BucketNotEmpty", "The bucket you tried to delete is not empty"),
            $"a bucket holding a written object must be refused BucketNotEmpty, got {S3Fidelity.Repr(refused)}");
        await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = twin });

        var deleted = await Outcome(() => s3.DeleteBucketAsync(bucket));
        Ensure(deleted == ("ok", null), $"a bucket holding only an open multipart upload must be deleted, got {S3Fidelity.Repr(deleted)}");
        var gone = await Outcome(() => s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket }));
        Ensure(
            gone == ("NoSuchBucket", "The specified bucket does not exist"),
            $"the deleted bucket's uploads must no longer be listable, got {S3Fidelity.Repr(gone)}");
        var part = await Outcome(() => S3Fidelity.UploadPartETag(s3, bucket, key, upload, 2, [.. Enumerable.Repeat((byte)'q', 1024)]));
        Ensure(
            part == ("NoSuchBucket", "The specified bucket does not exist"),
            $"the upload must be unusable once its bucket is deleted, got {S3Fidelity.Repr(part)}");
    }
}
