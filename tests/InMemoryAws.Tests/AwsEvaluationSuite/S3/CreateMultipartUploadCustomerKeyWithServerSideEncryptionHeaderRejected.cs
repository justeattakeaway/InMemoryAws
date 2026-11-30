// Translated from behavioral/s3/check_create_multipart_upload_customer_key_with_server_side_encryption_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-multipart-upload-customer-key-with-server-side-encryption-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateMultipartUploadCustomerKeyWithServerSideEncryptionHeaderRejected
{
    private const string Check = "create-multipart-upload-customer-key-with-server-side-encryption-header-rejected";

    private static readonly (string?, string?) Conflict = (
        "InvalidArgument",
        "Server Side Encryption with Customer provided key is incompatible with the encryption method specified");

    private static readonly (string?, string?) KeyRequired = (
        "InvalidRequest",
        "The object was stored using a form of Server Side Encryption. The correct parameters must be provided to retrieve the object.");

    /// <summary>
    /// CreateMultipartUpload with a customer-provided key and an x-amz-server-side-encryption
    /// header is refused as incompatible and opens no upload; with the key alone the upload completes
    /// and its object reads back only under that key.
    /// </summary>
    [Test]
    [DisplayName("s3.create-multipart-upload-customer-key-with-server-side-encryption-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-ssec-mpu-");
        // New general purpose buckets block SSE-C uploads until the bucket allows them.
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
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

        var customerKey = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes($"upload key {bucket}")));
        var partBytes = S3Fidelity.RepeatText("one part of a customer-key upload\n", 8);
        const string okKey = "uploads/accepted.bin";
        var started = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = okKey,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        });
        var uploadId = started.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, okKey, uploadId));
        Ensure(
            started.ServerSideEncryptionCustomerMethod == ServerSideEncryptionCustomerMethod.AES256,
            $"the SSE-C upload reported SSECustomerAlgorithm {Py.Repr(started.ServerSideEncryptionCustomerMethod?.Value)}");
        var part = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = okKey,
            UploadId = uploadId,
            PartNumber = 1,
            InputStream = new MemoryStream(partBytes),
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        });
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = okKey,
            UploadId = uploadId,
            PartETags = [S3Fidelity.Part(1, part.ETag)],
            SSECustomerAlgorithm = ServerSideEncryptionCustomerMethod.AES256,
            SSECustomerKey = customerKey,
        });
        using (var read = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = okKey,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        }))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.AsSpan().SequenceEqual(partBytes), $"the completed SSE-C upload read back {body.Length} bytes, not {partBytes.Length}");
        }

        var (code, status, message) = await S3Fidelity.ErrorWithStatus(() => s3.GetObjectAsync(bucket, okKey), "the request was expected to be refused but succeeded");
        Ensure(
            (code, message) == KeyRequired,
            $"GetObject of the SSE-C upload without its key was refused with {S3Fidelity.Repr((code, message))}, expected {S3Fidelity.Repr(KeyRequired)}");
        Ensure(status == 400, $"GetObject of the SSE-C upload without its key answered HTTP {status}, expected 400");

        const string badKey = "uploads/refused.bin";
        (code, status, message) = await S3Fidelity.ErrorWithStatus(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = bucket,
                Key = badKey,
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
                ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
                ServerSideEncryptionCustomerProvidedKey = customerKey,
            }),
            "the request was expected to be refused but succeeded");
        Ensure(
            (code, message) == Conflict,
            $"SSE-C with an SSE header was refused with {S3Fidelity.Repr((code, message))}, expected {S3Fidelity.Repr(Conflict)}");
        Ensure(status == 400, $"the conflicting CreateMultipartUpload answered HTTP {status}, expected 400");
        var opened = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, badKey);
        Ensure(opened.Count == 0, $"the refused CreateMultipartUpload left {opened.Count} upload(s) open");
        var missing = (await S3Fidelity.ErrorWithStatus(() => s3.GetObjectMetadataAsync(bucket, badKey), "the request was expected to be refused but succeeded")).Code;
        Ensure(missing == "404", $"HeadObject of the refused key answered {Py.Repr(missing)}, expected '404'");
    }
}
