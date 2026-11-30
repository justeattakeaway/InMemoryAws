// Translated from behavioral/s3/check_directory_bucket_multipart_with_customer_provided_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-multipart-with-customer-provided-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketMultipartWithCustomerProvidedKeyRejected
{
    private const string Plain = "plain-upload.bin";

    private const string CustomerKeyed = "customer-keyed-upload.bin";

    private static readonly byte[] CustomerKey = SHA256.HashData("customer-provided key for a refused upload"u8.ToArray());

    private static readonly (string?, string?) Refusal = ("NotImplemented", "This bucket does not support server side encryption with a customer provided key.");

    /// <summary>
    /// A directory bucket refuses a multipart upload that asks for a customer-provided key (SSE-C)
    /// and opens none, while the same upload without the key headers opens and completes.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-multipart-with-customer-provided-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bucket = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-dbssec-");

        var got = await S3Fidelity.ErrorPair(
            () => data.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = bucket,
                Key = CustomerKeyed,
                ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
                ServerSideEncryptionCustomerProvidedKey = Convert.ToBase64String(CustomerKey),
                ServerSideEncryptionCustomerProvidedKeyMD5 = Convert.ToBase64String(MD5.HashData(CustomerKey)),
            }),
            "expected a refusal, the call succeeded");
        Ensure(got == Refusal, $"a multipart upload with SSE-C headers answered {S3Fidelity.Repr(got)}, want {S3Fidelity.Repr(Refusal)}");

        var uploadId = (await data.InitiateMultipartUploadAsync(bucket, Plain)).UploadId;
        var listing = await data.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket });
        var openKeys = (listing.MultipartUploads ?? []).Select(u => u.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(openKeys.SequenceEqual([Plain]), $"in-progress uploads were {Py.Repr(openKeys)}, want only {Py.Repr(Plain)}");

        var payload = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("bytes stored under the bucket default encryption\n", 32)));
        var etag = await S3Fidelity.UploadPartETag(data, bucket, Plain, uploadId, 1, payload);
        await S3Fidelity.Complete(data, bucket, Plain, uploadId, new PartETag(1, etag));
        var head = await data.GetObjectMetadataAsync(bucket, Plain);
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"the completed object reported ServerSideEncryption {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        Ensure(
            head.ServerSideEncryptionCustomerMethod is null || head.ServerSideEncryptionCustomerMethod == ServerSideEncryptionCustomerMethod.None,
            $"the completed object reported SSECustomerAlgorithm {Py.Repr(head.ServerSideEncryptionCustomerMethod?.Value)}");
        var body = await S3Fidelity.GetBytes(data, bucket, Plain);
        Ensure(body.SequenceEqual(payload), $"the completed object holds {body.Length} bytes, want {payload.Length}");

        var missing = await S3Fidelity.ErrorPair(() => data.GetObjectAsync(bucket, CustomerKeyed), "expected a refusal, the call succeeded");
        Ensure(missing == ("NoSuchKey", "The specified key does not exist."), $"a read of the refused key answered {S3Fidelity.Repr(missing)}, want NoSuchKey");
    }
}
