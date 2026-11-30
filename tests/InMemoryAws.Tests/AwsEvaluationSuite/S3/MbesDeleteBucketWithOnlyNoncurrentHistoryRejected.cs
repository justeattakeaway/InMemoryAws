// Translated from behavioral/s3/check_mbes_delete_bucket_with_only_noncurrent_history_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-delete-bucket-with-only-noncurrent-history-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesDeleteBucketWithOnlyNoncurrentHistoryRejected
{
    private const string BucketNotEmptyMessage =
        "The bucket you tried to delete is not empty. You must delete all versions in the bucket.";

    /// <summary>
    /// A bucket with no current keys but surviving version history refuses DeleteBucket until that
    /// history is purged by version id; a bucket holding only a pending, never-completed multipart
    /// upload does not, because an incomplete upload is never an object and never counts as history.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-delete-bucket-with-only-noncurrent-history-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "backup");
        var service = Service(bucket);
        var key = $"{service}-file1.txt";
        await Put(s3, bucket, key, File1);
        await s3.DeleteObjectAsync(bucket, key);
        Ensure((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).KeyCount == 0, "the key listing must be empty");

        var refusal = await Error(() => s3.DeleteBucketAsync(bucket));
        Ensure(
            refusal == ("BucketNotEmpty", 409, BucketNotEmptyMessage),
            $"a bucket holding only noncurrent history must refuse deletion with ('BucketNotEmpty', 409, {Py.Repr(BucketNotEmptyMessage)}); got {Py.Repr(refusal)}");
        var left = await Entries(s3, bucket);
        Ensure(
            left.Select(e => e.Kind).Order(StringComparer.Ordinal).SequenceEqual(["marker", "version"]),
            $"the rejected delete must leave the version and its marker in place; got {Repr(left)}");

        // Positive control: the same call succeeds once the history is purged by version id.
        Ensure(await Purge(s3, bucket) == 2, "the purge must remove the one version and the one marker");
        await s3.DeleteBucketAsync(bucket);
        var gone = await Error(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket }));
        Ensure(
            gone == ("NoSuchBucket", 404, NoSuchBucketMessage),
            $"the purged bucket must have been deleted; listing it answered {Py.Repr(gone)}");

        // A different kind of "not current" state: a multipart upload that was started but never
        // completed or aborted. It holds no key, no version and no marker, so it must not be graded
        // like the history above.
        var bucket2 = await Bucket(ctx, "pending-upload", versioned: false);
        var key2 = $"{service}-file2.txt";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket2, key2)).UploadId;
        var pending = (await s3.ListMultipartUploadsAsync(bucket2)).MultipartUploads ?? [];
        Ensure(
            pending.Select(u => u.UploadId).SequenceEqual([uploadId]),
            $"the fresh bucket must show exactly the one pending upload; got {Py.Repr(pending.Select(u => u.UploadId).ToList())}");
        await s3.DeleteBucketAsync(bucket2);
        var gone2 = await Error(() => s3.ListMultipartUploadsAsync(bucket2));
        Ensure(
            gone2 == ("NoSuchBucket", 404, NoSuchBucketMessage),
            $"a pending multipart upload must not block DeleteBucket; the deleted bucket answered {Py.Repr(gone2)} instead of ('NoSuchBucket', 404, {Py.Repr(NoSuchBucketMessage)})");
    }
}
