// Translated from behavioral/s3/check_directory_bucket_delete_with_in_progress_multipart_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-with-in-progress-multipart-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteWithInProgressMultipartUploadRejected
{
    /// <summary>
    /// Zone IDs serving S3 Express One Zone, per Region; zone IDs name the same physical zone in
    /// every account, unlike zone names.
    /// </summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    /// <summary>
    /// A directory bucket holding only an in-progress multipart upload cannot be deleted; once the
    /// upload is aborted the same delete succeeds and the bucket is gone.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-with-in-progress-multipart-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var zonal = ctx.S3;
        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones), $"no S3 Express One Zone zone IDs listed for Region {Py.Repr(ctx.Region)}");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, FidelityContext.UniqueName("sim2real-dbmpu-"), zones, cleanup: false);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, bucket));

        var upload = (await zonal.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = "staging/blob.bin" })).UploadId;
        ctx.OnCleanup(async () =>
        {
            try
            {
                foreach (var open in (await zonal.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket })).MultipartUploads ?? [])
                {
                    await zonal.AbortMultipartUploadAsync(bucket, open.Key, open.UploadId);
                }
            }
            catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchBucket" or "NoSuchUpload")
            {
            }
        });
        await zonal.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = "staging/blob.bin",
            UploadId = upload,
            PartNumber = 1,
            InputStream = new MemoryStream(S3Fidelity.RepeatText("in-progress part ", 64)),
        });
        var listed = (await zonal.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).KeyCount;
        Ensure(listed == 0, $"the bucket should hold no completed object, ListObjectsV2 KeyCount was {Py.Repr(listed)}");

        var (code, message) = await S3Fidelity.ClientError(() => control.DeleteBucketAsync(bucket), "the call was accepted");
        Ensure(
            (code, message) == ("BucketNotEmpty", "The bucket you tried to delete is not empty"),
            $"DeleteBucket with an in-progress upload was refused with ({Py.Repr(code)}, {Py.Repr(message)})");
        await control.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
        var pending = await OpenUploads(zonal, bucket);
        Ensure(pending.SequenceEqual(["staging/blob.bin"]), $"the upload should survive the refused delete, saw {Py.Repr(pending)}");

        await zonal.AbortMultipartUploadAsync(bucket, "staging/blob.bin", upload);
        pending = await OpenUploads(zonal, bucket);
        Ensure(pending.Count == 0, $"aborted upload still listed: {Py.Repr(pending)}");

        await control.DeleteBucketAsync(bucket);
        var status = await Gone(ctx, control, bucket);
        Ensure(status == 404, $"HeadBucket on the deleted directory bucket answered {status}, expected 404");
    }

    private static async Task<List<string>> OpenUploads(Amazon.S3.IAmazonS3 s3, string bucket) =>
        [.. ((await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket })).MultipartUploads ?? []).Select(u => u.Key)];

    /// <summary>Poll HeadBucket until the deleted bucket answers 404; returns the last status seen.</summary>
    private static async Task<int> Gone(FidelityContext ctx, Amazon.S3.IAmazonS3 control, string bucket)
    {
        var deadline = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => control.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
            var status = error is null ? 200 : (int)error.StatusCode;
            if (status == 404 || clock.Elapsed.TotalSeconds > deadline)
            {
                return status;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
