// Translated from behavioral/s3/check_sse_c_multipart_upload_completes_without_customer_key_headers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sse-c-multipart-upload-completes-without-customer-key-headers</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseCMultipartUploadCompletesWithoutCustomerKeyHeaders
{
    private const string Check = "sse-c-multipart-upload-completes-without-customer-key-headers";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// An SSE-C multipart upload made without a checksum algorithm completes with no SSE-C
    /// headers on CompleteMultipartUpload, and the assembled object is readable only with the key.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CompleteMultipartUpload.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/blocking-unblocking-s3-c-encryption-gpb.html
    /// </summary>
    [Test]
    [DisplayName("s3.sse-c-multipart-upload-completes-without-customer-key-headers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // No flexible checksums, so the upload is not one "created using a checksum algorithm".
        var s3 = ctx.S3Client(requestChecksumCalculation: RequestChecksumCalculation.WHEN_REQUIRED);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-ssecmpu-");

        // New buckets refuse SSE-C writes until the bucket's encryption rule unblocks it.
        await SseCChecksumMultipartCompleteWithoutCustomerKeyRejected.AllowSseC(s3, bucket);

        var keyBytes = S3Fidelity.RandomBytes(32);
        var keyB64 = Convert.ToBase64String(keyBytes);
        var keyMd5 = Convert.ToBase64String(S3Fidelity.Md5(keyBytes));
        const string obj = "assembled/object.bin";
        var part1 = S3Fidelity.RandomBytes(5 * Mib);
        var part2 = S3Fidelity.RandomBytes(Mib / 2);

        var up = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = obj,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = keyB64,
        });
        var uploadId = up.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, obj, uploadId));
        Ensure(up.ServerSideEncryptionCustomerProvidedKeyMD5 == keyMd5, $"CreateMultipartUpload echoed key MD5 {Py.Repr(up.ServerSideEncryptionCustomerProvidedKeyMD5)}, expected {Py.Repr(keyMd5)}");
        var etags = new List<PartETag>();
        foreach (var (number, body) in new[] { (1, part1), (2, part2) })
        {
            var res = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = obj,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(body),
                ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
                ServerSideEncryptionCustomerProvidedKey = keyB64,
            });
            etags.Add(S3Fidelity.Part(number, res.ETag));
        }

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = obj, UploadId = uploadId, PartETags = etags });
        Ensure(done.ETag.Trim('"').EndsWith("-2", StringComparison.Ordinal), $"CompleteMultipartUpload ETag {Py.Repr(done.ETag)} lacks the two-part suffix");

        var remaining = (await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = obj })).MultipartUploads ?? [];
        Ensure(remaining.Count == 0, $"the completed upload is still listed as open: {Py.Repr(remaining.Select(u => u.UploadId).ToList())}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
        {
            BucketName = bucket,
            Key = obj,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = keyB64,
        });
        var stored = (head.ServerSideEncryptionCustomerMethod?.Value, head.ServerSideEncryptionCustomerProvidedKeyMD5, head.ContentLength);
        Ensure(
            stored == ("AES256", keyMd5, part1.Length + part2.Length),
            $"HeadObject with the key reported (algorithm, key MD5, length) {Py.Repr(stored)}, expected "
            + $"('AES256', {Py.Repr(keyMd5)}, {part1.Length + part2.Length})");

        using (var got = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = obj,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = keyB64,
        }))
        {
            var data = await S3Fidelity.ReadBody(got);
            Ensure(
                data.AsSpan().SequenceEqual([.. part1, .. part2]),
                $"GetObject with the key returned {data.Length} bytes that are not the two parts in order ({part1.Length + part2.Length} bytes)");
            Ensure(got.ServerSideEncryptionCustomerProvidedKeyMD5 == keyMd5, $"GetObject echoed key MD5 {Py.Repr(got.ServerSideEncryptionCustomerProvidedKeyMD5)}, expected {Py.Repr(keyMd5)}");
        }

        var keyless = await S3Fidelity.BotoError(() => s3.GetObjectAsync(bucket, obj), "expected a refusal, but the call succeeded");
        Ensure(
            keyless == ("InvalidRequest", 400,
                "The object was stored using a form of Server Side Encryption. "
                + "The correct parameters must be provided to retrieve the object."),
            $"GetObject without the key answered {Py.Repr(keyless)}");
    }
}
