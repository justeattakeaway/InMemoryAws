// Translated from behavioral/s3/check_get_part_reports_the_storage_class_an_open_upload_started_with.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-reports-the-storage-class-an-open-upload-started-with</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartReportsTheStorageClassAnOpenUploadStartedWith
{
    private const string Check = "get-part-reports-the-storage-class-an-open-upload-started-with";

    private static async Task<string?> ListedClass(IAmazonS3 s3, string bucket, string key)
    {
        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = key })).S3Objects ?? [];
        var matches = listed.Where(o => o.Key == key).Select(o => o.StorageClass?.Value).ToList();
        Ensure(matches.Count == 1, $"listing {Py.Repr(key)} found {matches.Count} entries");
        return matches[0];
    }

    /// <summary>
    /// An upload created under an INTELLIGENT_TIERING bucket default keeps that class after the
    /// default returns to STANDARD: GetPart reports it while the upload is IN_PROGRESS and once it is
    /// COMPLETED, while an object written after the change is stored as STANDARD.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-reports-the-storage-class-an-open-upload-started-with")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpcls-");
        const string key = "tiered/upload.bin";
        const string laterKey = "plain/after-revert.txt";
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "INTELLIGENT_TIERING");
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "STANDARD");
        var current = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(current == "STANDARD", $"the reverted default read back as {Py.Repr(current)}");

        var payload = "bytes for a part uploaded after the default changed"u8.ToArray();
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, payload);
        var (openRead, openBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1);
        Ensure(
            openRead.MultipartUploadStatus?.Value == "IN_PROGRESS",
            $"the open upload reported status {Py.Repr(openRead.MultipartUploadStatus?.Value)}");
        Ensure(
            openRead.StorageClass?.Value == "INTELLIGENT_TIERING",
            $"the open upload's part reported class {Py.Repr(openRead.StorageClass?.Value)}");
        Ensure(openRead.ETag == etag, "the open upload's part ETag differs from UploadPart's");
        Ensure(openBody.SequenceEqual(payload), $"the open upload served {Py.Repr(openBody)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = laterKey, ContentBody = "written under the STANDARD default" });
        var laterClass = await ListedClass(s3, bucket, laterKey);
        Ensure(laterClass == "STANDARD", $"an object written after the revert lists as {Py.Repr(laterClass)}");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, new PartETag(1, etag));
        var (done, doneBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1);
        Ensure(
            done.MultipartUploadStatus?.Value == "COMPLETED",
            $"the completed upload reported status {Py.Repr(done.MultipartUploadStatus?.Value)}");
        Ensure(
            done.StorageClass?.Value == "INTELLIGENT_TIERING",
            $"the completed part reported class {Py.Repr(done.StorageClass?.Value)}");
        Ensure(doneBody.SequenceEqual(payload), $"the completed upload served {Py.Repr(doneBody)}");
        var headClass = (await s3.GetObjectMetadataAsync(bucket, key)).StorageClass?.Value;
        Ensure(headClass == "INTELLIGENT_TIERING", $"HeadObject reports class {Py.Repr(headClass)}");
        var listed = await ListedClass(s3, bucket, key);
        Ensure(listed == "INTELLIGENT_TIERING", $"the completed object lists as {Py.Repr(listed)}");
    }
}
