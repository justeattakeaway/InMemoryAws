// Translated from behavioral/s3/check_copy_object_ssec_source_with_a_non_aes256_algorithm_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-ssec-source-with-a-non-aes256-algorithm-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectSsecSourceWithANonAes256AlgorithmRejected
{
    private static readonly byte[] Payload = S3Fidelity.RepeatText("quarterly ledger, customer-key encrypted\n", 64);

    /// <summary>
    /// CopyObject from an SSE-C source refuses a copy-source customer algorithm other than AES256
    /// and writes no destination; the same copy naming AES256 decrypts the source and succeeds.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ServerSideEncryptionCustomerKeys.html
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-ssec-source-with-a-non-aes256-algorithm-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ssecalg-");
        // Allow customer-provided keys on this bucket: block only unencrypted writes.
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
        var customerKey = S3Fidelity.B64(RandomNumberGenerator.GetBytes(32));
        const string src = "in/ledger.bin";
        const string dst = "out/ledger.bin";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = src,
            InputStream = new MemoryStream(Payload),
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = customerKey,
        });

        var got = await S3Fidelity.ErrorPair(() => s3.CopyObjectAsync(Copy(bucket, src, dst, new ServerSideEncryptionCustomerMethod("AES128"), customerKey)), "the call was expected to be refused but succeeded");
        Ensure(got == ("InvalidEncryptionAlgorithmError", "The Encryption request you specified is not valid. Supported value: AES256."),
            $"a copy-source customer algorithm of AES128 was answered {S3Fidelity.Repr(got)}");
        var leftover = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, dst), "the call was expected to be refused but succeeded");
        Ensure(leftover.Code == "404", $"the refused copy left a destination object: {S3Fidelity.Repr(leftover)}");

        var done = await s3.CopyObjectAsync(Copy(bucket, src, dst, ServerSideEncryptionCustomerMethod.AES256, customerKey));
        Ensure(done.ServerSideEncryptionMethod?.Value == "AES256", $"the copy into a default SSE-S3 bucket reported {Py.Repr(done.ServerSideEncryptionMethod?.Value)}");
        using var copied = await s3.GetObjectAsync(bucket, dst);
        var body = await S3Fidelity.ReadBody(copied);
        Ensure(SHA256.HashData(body).SequenceEqual(SHA256.HashData(Payload)), $"the copy holds {body.Length} bytes that differ from the {Payload.Length}-byte source");
        Ensure(copied.ServerSideEncryptionCustomerMethod is null || copied.ServerSideEncryptionCustomerMethod == ServerSideEncryptionCustomerMethod.None,
            $"the destination, written without a customer key, still reports SSE-C {Py.Repr(copied.ServerSideEncryptionCustomerMethod?.Value)}");
    }

    private static CopyObjectRequest Copy(string bucket, string src, string dst, ServerSideEncryptionCustomerMethod algorithm, string key) => new()
    {
        SourceBucket = bucket,
        SourceKey = src,
        DestinationBucket = bucket,
        DestinationKey = dst,
        CopySourceServerSideEncryptionCustomerMethod = algorithm,
        CopySourceServerSideEncryptionCustomerProvidedKey = key,
    };
}
