// Translated from behavioral/s3/check_create_multipart_upload_in_express_onezone_class_on_a_general_purpose_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-multipart-upload-in-express-onezone-class-on-a-general-purpose-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateMultipartUploadInExpressOnezoneClassOnAGeneralPurposeBucketRejected
{
    private const string Check = "create-multipart-upload-in-express-onezone-class-on-a-general-purpose-bucket-rejected";

    /// <summary>
    /// A general purpose bucket refuses to start a multipart upload in the S3 Express One Zone
    /// class and opens no upload; one started in ONEZONE_IA completes into an object of that class.
    /// </summary>
    [Test]
    [DisplayName("s3.create-multipart-upload-in-express-onezone-class-on-a-general-purpose-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.GeneralPurposeBucket(ctx, s3, "sim2real-mpuexp-", Check);

        const string key = "assembled.bin";
        var got = await S3Fidelity.ClientError(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, StorageClass = S3StorageClass.ExpressOnezone }),
            "the request should have been refused, got a success");
        Ensure(got == ("InvalidStorageClass", "The storage class you specified is not valid"), $"CreateMultipartUpload in EXPRESS_ONEZONE answered {S3Fidelity.Repr(got)}");
        var stray = await OpenUploads(s3, bucket, key);
        Ensure(stray.Count == 0, $"the refused request left {stray.Count} open upload(s) for {Py.Repr(key)}");

        var uid = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, StorageClass = S3StorageClass.OneZoneInfrequentAccess })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uid));
        var listed = await OpenUploads(s3, bucket, key);
        Ensure(listed.SequenceEqual([uid]), $"after one accepted start, {Py.Repr(key)} lists {listed.Count} open upload(s), expected only it");
        var chunk = "single small final part"u8.ToArray();
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uid, 1, chunk);
        await S3Fidelity.Complete(s3, bucket, key, uid, S3Fidelity.Part(1, etag));
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.StorageClass?.Value == "ONEZONE_IA", $"the completed upload has class {Py.Repr(head.StorageClass?.Value)}, expected ONEZONE_IA");
        var back = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(back.SequenceEqual(chunk), $"the completed object read back as {Py.Repr(back)}");
    }

    private static async Task<List<string>> OpenUploads(Amazon.S3.IAmazonS3 s3, string bucket, string key) =>
        [.. ((await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = key })).MultipartUploads ?? [])
            .Where(u => u.Key == key)
            .Select(u => u.UploadId)];
}
