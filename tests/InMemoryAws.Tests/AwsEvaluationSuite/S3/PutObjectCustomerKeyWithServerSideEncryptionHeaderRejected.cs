// Translated from behavioral/s3/check_put_object_customer_key_with_server_side_encryption_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-customer-key-with-server-side-encryption-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectCustomerKeyWithServerSideEncryptionHeaderRejected
{
    private const string Check = "put-object-customer-key-with-server-side-encryption-header-rejected";

    private static readonly (string?, string?) Conflict = (
        "InvalidArgument",
        "Server Side Encryption with Customer provided key is incompatible with the encryption method specified");

    /// <summary>
    /// A PutObject carrying a customer-provided key and an x-amz-server-side-encryption header is
    /// refused as incompatible and stores nothing; either encryption alone is accepted and stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ServerSideEncryptionCustomerKeys.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-customer-key-with-server-side-encryption-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-ssec-put-");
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

        var customerKey = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes($"customer key {bucket}")));
        var payload = Encoding.UTF8.GetBytes("customer-key payload\n");

        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "ssec/only.txt",
            InputStream = new MemoryStream(payload),
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        });
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
        {
            BucketName = bucket,
            Key = "ssec/only.txt",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        });
        Ensure(
            head.ServerSideEncryptionCustomerMethod?.Value == "AES256",
            $"an SSE-C object reported SSECustomerAlgorithm {Py.Repr(head.ServerSideEncryptionCustomerMethod?.Value)}");
        Ensure(
            string.IsNullOrEmpty(head.ServerSideEncryptionMethod?.Value),
            $"an SSE-C object also reported ServerSideEncryption {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        using (var read = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = "ssec/only.txt",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        }))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.AsSpan().SequenceEqual(payload), $"the SSE-C object read back as {Py.Repr(body)}, expected {Py.Repr(payload)}");
        }

        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "sse/only.txt",
            InputStream = new MemoryStream(payload),
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
        });
        var plain = await s3.GetObjectMetadataAsync(bucket, "sse/only.txt");
        Ensure(
            plain.ServerSideEncryptionMethod?.Value == "AES256",
            $"an SSE-S3 object reported ServerSideEncryption {Py.Repr(plain.ServerSideEncryptionMethod?.Value)}");

        // boto3 sends both headers; the .NET SDK drops x-amz-server-side-encryption beside an SSE-C key,
        // so a before-sign hook puts it back.
        var both = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is PutObjectRequest && S3Fidelity.RequestHeader(request, "x-amz-server-side-encryption") is null)
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-server-side-encryption", "AES256");
            }
        });
        var (code, status, message) = await S3Fidelity.ErrorWithStatus(
            () => both.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = "both/refused.txt",
                InputStream = new MemoryStream(payload),
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
                ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
                ServerSideEncryptionCustomerProvidedKey = customerKey,
            }),
            "the request was expected to be refused but succeeded");
        Ensure(
            (code, message) == Conflict,
            $"SSE-C with an SSE header was refused with {S3Fidelity.Repr((code, message))}, expected {S3Fidelity.Repr(Conflict)}");
        Ensure(status == 400, $"the conflicting PutObject answered HTTP {status}, expected 400");

        var stored = await S3CoreFidelity.ListAllKeys(s3, bucket, "both/");
        Ensure(stored.Count == 0, $"the refused PutObject left objects behind: {Py.Repr(stored)}");
        var missing = (await S3Fidelity.ErrorWithStatus(() => s3.GetObjectMetadataAsync(bucket, "both/refused.txt"), "the request was expected to be refused but succeeded")).Code;
        Ensure(missing == "404", $"HeadObject of the refused key answered {Py.Repr(missing)}, expected '404'");
    }
}
