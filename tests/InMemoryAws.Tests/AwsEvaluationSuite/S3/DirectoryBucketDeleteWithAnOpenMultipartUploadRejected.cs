// Translated from behavioral/s3/check_directory_bucket_delete_with_an_open_multipart_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-with-an-open-multipart-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteWithAnOpenMultipartUploadRejected
{
    /// <summary>Zone IDs offering S3 Express One Zone; a directory bucket's name carries one of them.</summary>
    private static readonly Dictionary<string, string> AzIdFor = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["eu-central-1"] = "euc1-az1",
        ["ap-northeast-1"] = "apne1-az4",
    };

    /// <summary>
    /// A directory bucket that lists no objects but holds an in-progress multipart upload refuses
    /// DeleteBucket and keeps the upload; after AbortMultipartUpload the same delete succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-with-an-open-multipart-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(AzIdFor.TryGetValue(ctx.Region, out var zone), $"no directory-bucket zone ID listed for region {Py.Repr(ctx.Region)}");
        var ctrl = ctx.S3Control;
        var zonal = ctx.S3;
        var bucket = $"{FidelityContext.UniqueName("sim2real-dbmpu-")}--{zone}--x-s3";
        const string key = "uploads/video-part-set.bin";

        await S3Fidelity.CreateDirectoryBucketRaw(ctrl, bucket, zone);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctrl, bucket));
        var uploadId = (await zonal.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(async () =>
        {
            try
            {
                await zonal.AbortMultipartUploadAsync(bucket, key, uploadId);
            }
            catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchBucket" or "NoSuchUpload")
            {
            }
        });
        await zonal.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = 1,
            InputStream = new MemoryStream(S3Fidelity.Repeat('p', 1024)),
        });

        var objects = await zonal.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(objects.KeyCount == 0, $"an open upload surfaced as objects {Py.Repr(S3Fidelity.SortedKeys(objects))}");

        var got = await S3Fidelity.ClientError(() => ctrl.DeleteBucketAsync(bucket), "expected a refusal, got a success");
        var (code, message) = got;
        Ensure(code == "BucketNotEmpty", $"DeleteBucket with an open multipart upload answered {S3Fidelity.Repr(got)}");
        Ensure(message == "The bucket you tried to delete is not empty", $"the refusal's message was {Py.Repr(message)}");

        Ensure((await S3Fidelity.DirectoryBucketNames(ctrl)).Contains(bucket), "the refused DeleteBucket removed the bucket from ListDirectoryBuckets");
        var uploads = await OpenUploads(zonal, bucket);
        Ensure(uploads.SequenceEqual([uploadId]), $"after the refused delete the open uploads were {Py.Repr(uploads)}");

        await zonal.AbortMultipartUploadAsync(bucket, key, uploadId);
        Ensure((await OpenUploads(zonal, bucket)).Count == 0, "AbortMultipartUpload left the upload listed");
        await ctrl.DeleteBucketAsync(bucket);

        // A deleted bucket may stay listed for a while, but it serves no further request.
        ctx.OnCleanup(async () =>
        {
            try
            {
                await zonal.DeleteObjectAsync(bucket, "after-delete.txt");
            }
            catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchBucket" or "NoSuchKey")
            {
            }
        });
        var (goneCode, goneMessage) = await S3Fidelity.ClientError(
            () => zonal.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after-delete.txt", ContentBody = "x" }),
            "expected a refusal, got a success");
        Ensure(goneCode == "NoSuchBucket", $"a write to the deleted bucket answered code {Py.Repr(goneCode)}");
        Ensure(goneMessage == "The specified bucket does not exist.", $"a write to the deleted bucket answered message {Py.Repr(goneMessage)}");
    }

    private static async Task<List<string>> OpenUploads(Amazon.S3.IAmazonS3 zonal, string bucket) =>
        [.. ((await zonal.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket })).MultipartUploads ?? []).Select(u => u.UploadId)];
}
