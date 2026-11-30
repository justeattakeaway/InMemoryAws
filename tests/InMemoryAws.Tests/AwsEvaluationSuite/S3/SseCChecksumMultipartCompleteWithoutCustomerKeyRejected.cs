// Translated from behavioral/s3/check_sse_c_checksum_multipart_complete_without_customer_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sse-c-checksum-multipart-complete-without-customer-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseCChecksumMultipartCompleteWithoutCustomerKeyRejected
{
    private const string Check = "sse-c-checksum-multipart-complete-without-customer-key-rejected";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// An SSE-C multipart upload created with a checksum algorithm cannot be completed without
    /// the customer key headers; nothing is assembled, and the same call with the key completes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CompleteMultipartUpload.html
    /// </summary>
    [Test]
    [DisplayName("s3.sse-c-checksum-multipart-complete-without-customer-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Client(requestChecksumCalculation: RequestChecksumCalculation.WHEN_REQUIRED);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-ssecsum-");

        // SSE-C writes are blocked on a new bucket until its encryption rule allows them.
        await AllowSseC(s3, bucket);

        var secret = S3Fidelity.RandomBytes(32);
        var secretB64 = Convert.ToBase64String(secret);
        var secretMd5 = Convert.ToBase64String(S3Fidelity.Md5(secret));
        const string obj = "checksummed/object.bin";
        var first = S3Fidelity.RandomBytes(5 * Mib);
        var second = S3Fidelity.RandomBytes(Mib);

        var mpu = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = obj,
            ChecksumAlgorithm = ChecksumAlgorithm.SHA256,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = secretB64,
        });
        var uploadId = mpu.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, obj, uploadId));
        Ensure(mpu.ChecksumAlgorithm?.Value == "SHA256", $"CreateMultipartUpload echoed ChecksumAlgorithm {Py.Repr(mpu.ChecksumAlgorithm?.Value)}");

        var parts = new List<PartETag>();
        foreach (var (number, body) in new[] { (1, first), (2, second) })
        {
            var digest = S3Fidelity.Sha256B64(body);
            var res = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = obj,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(body),
                ChecksumSHA256 = digest,
                ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
                ServerSideEncryptionCustomerProvidedKey = secretB64,
            });
            Ensure(res.ChecksumSHA256 == digest, $"UploadPart {number} stored checksum {Py.Repr(res.ChecksumSHA256)}, sent {Py.Repr(digest)}");
            parts.Add(new PartETag { PartNumber = number, ETag = res.ETag, ChecksumSHA256 = digest });
        }

        var keyless = await S3Fidelity.ErrorTriple(() => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = obj, UploadId = uploadId, PartETags = parts }));
        Ensure(
            keyless == ("InvalidRequest", 400,
                "The object was stored using a form of Server Side Encryption. Correct SSE-C request "
                + "parameters are required for this request when specifying checksums for each part."),
            $"CompleteMultipartUpload without the key answered {Py.Repr(keyless)}");

        var stillOpen = ((await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = obj })).MultipartUploads ?? []).Select(u => u.UploadId).ToList();
        Ensure(
            stillOpen.Count == 1 && stillOpen[0] == uploadId,
            $"after the refused completion the open uploads for the key were {stillOpen.Count} (expected exactly the one created)");
        var absent = await S3Fidelity.BotoError(
            () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = bucket,
                Key = obj,
                ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
                ServerSideEncryptionCustomerProvidedKey = secretB64,
            }),
            "the call was expected to be refused");
        Ensure(absent == ("404", 404, "Not Found"), $"HeadObject after the refusal answered {Py.Repr(absent)}");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = obj,
            UploadId = uploadId,
            PartETags = parts,
            SSECustomerAlgorithm = "AES256",
            SSECustomerKey = secretB64,
            SSECustomerKeyMD5 = secretMd5,
        });
        Ensure(done.ETag.Trim('"').EndsWith("-2", StringComparison.Ordinal), $"CompleteMultipartUpload with the key gave ETag {Py.Repr(done.ETag)}, not a two-part ETag");
        using var got = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = obj,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = secretB64,
        });
        var data = await S3Fidelity.ReadBody(got);
        Ensure(data.AsSpan().SequenceEqual([.. first, .. second]), $"GetObject returned {data.Length} bytes, not the {first.Length + second.Length} uploaded in order");
        Ensure(got.ServerSideEncryptionCustomerProvidedKeyMD5 == secretMd5, $"GetObject echoed key MD5 {Py.Repr(got.ServerSideEncryptionCustomerProvidedKeyMD5)}, expected {Py.Repr(secretMd5)}");
    }

    /// <summary>The bucket encryption rule that unblocks SSE-C writes.</summary>
    internal static Task AllowSseC(IAmazonS3 s3, string bucket) => s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
    {
        BucketName = bucket,
        ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
        {
            ServerSideEncryptionRules =
            [
                new ServerSideEncryptionRule
                {
                    ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                    BlockedEncryptionTypes = new BlockedEncryptionTypes { EncryptionType = ["NONE"] },
                },
            ],
        },
    });
}
