// Translated from behavioral/s3/check_copy_object_customer_key_destination_with_server_side_encryption_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-customer-key-destination-with-server-side-encryption-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectCustomerKeyDestinationWithServerSideEncryptionHeaderRejected
{
    private const string Check = "copy-object-customer-key-destination-with-server-side-encryption-header-rejected";

    private static readonly (string? Code, string? Message) Conflict = ("InvalidArgument",
        "Server Side Encryption with Customer provided key is incompatible with the encryption method specified");

    /// <summary>
    /// CopyObject asking for a customer-key destination and an x-amz-server-side-encryption header
    /// is refused as incompatible and writes no copy; a copy under the customer key alone is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CopyObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-customer-key-destination-with-server-side-encryption-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-ssec-copy-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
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

        const string sourceKey = "src/original.txt";
        var payload = "bytes copied between keys\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = sourceKey, InputStream = new MemoryStream(payload) });
        var customerKey = S3Fidelity.B64(SHA256.HashData(Encoding.UTF8.GetBytes($"copy key {bucket}")));
        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = sourceKey,
            DestinationBucket = bucket,
            DestinationKey = "dst/accepted.txt",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        });
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
        {
            BucketName = bucket,
            Key = "dst/accepted.txt",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        });
        Ensure(head.ServerSideEncryptionCustomerMethod?.Value == "AES256", $"the SSE-C copy reported SSECustomerAlgorithm {Py.Repr(head.ServerSideEncryptionCustomerMethod?.Value)}");
        using (var read = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = "dst/accepted.txt",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        }))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.SequenceEqual(payload), $"the SSE-C copy read back as {Py.Repr(body)}, expected {Py.Repr(payload)}");
        }

        var (code, status, message) = await S3Fidelity.ErrorTriple(() => s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = sourceKey,
            DestinationBucket = bucket,
            DestinationKey = "dst/refused.txt",
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        }));
        Ensure((code, message) == Conflict, $"SSE-C with an SSE header was refused with {S3Fidelity.Repr((code, message))}, expected {S3Fidelity.Repr(Conflict)}");
        Ensure(status == 400, $"the conflicting CopyObject answered HTTP {status}, expected 400");

        var copies = (await S3CoreFidelity.ListAllKeys(s3, bucket, "dst/")).Order(StringComparer.Ordinal).ToList();
        Ensure(copies.SequenceEqual(["dst/accepted.txt"]), $"after the refused copy the destination prefix holds {Py.Repr(copies)}, expected only the accepted copy");
        var original = await S3Fidelity.GetBytes(s3, bucket, sourceKey);
        Ensure(original.SequenceEqual(payload), $"the copy source changed to {Py.Repr(original)}");
    }
}
