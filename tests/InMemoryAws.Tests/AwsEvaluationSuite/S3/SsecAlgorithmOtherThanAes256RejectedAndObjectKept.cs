// Translated from behavioral/s3/check_ssec_algorithm_other_than_aes256_rejected_and_object_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.ssec-algorithm-other-than-aes256-rejected-and-object-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class SsecAlgorithmOtherThanAes256RejectedAndObjectKept
{
    private const string Check = "ssec-algorithm-other-than-aes256-rejected-and-object-kept";
    private const string Unexpected = "the call was expected to be refused but succeeded";

    private static readonly (string, string) Unsupported =
        ("InvalidEncryptionAlgorithmError", "The Encryption request you specified is not valid. Supported value: AES256.");

    /// <summary>
    /// With customer-provided keys allowed, S3 accepts only the AES256 algorithm: AES128 on a
    /// put, a get or a multipart start is refused, and the stored object keeps its first bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.ssec-algorithm-other-than-aes256-rejected-and-object-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-behav-ssec-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true));
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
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

        var customerKey = SHA256.HashData(Encoding.UTF8.GetBytes(bucket));
        var keyB64 = Convert.ToBase64String(customerKey);
#pragma warning disable CA5351 // SSE-C sends the key's MD5.
        var keyMd5 = Convert.ToBase64String(MD5.HashData(customerKey));
#pragma warning restore CA5351
        var original = "first write, sealed with the customer key\n"u8.ToArray();
        const string key = "sealed/report.txt";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(original),
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = keyB64,
        });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await s3.DeleteObjectAsync(bucket, key);
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
            {
            }
        });

        var aes128 = new ServerSideEncryptionCustomerMethod("AES128");
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                ContentBody = "overwrite attempt\n",
                ServerSideEncryptionCustomerMethod = aes128,
                ServerSideEncryptionCustomerProvidedKey = keyB64,
            }),
            Unexpected);
        Ensure(got == Unsupported, $"a put naming AES128 answered {S3Fidelity.Repr(got)}, expected {Py.Repr(Unsupported)}");

        got = await S3Fidelity.ErrorPair(
            () => s3.GetObjectAsync(new GetObjectRequest
            {
                BucketName = bucket,
                Key = key,
                ServerSideEncryptionCustomerMethod = aes128,
                ServerSideEncryptionCustomerProvidedKey = keyB64,
            }),
            Unexpected);
        Ensure(got == Unsupported, $"a get naming AES128 answered {S3Fidelity.Repr(got)}, expected {Py.Repr(Unsupported)}");

        got = await S3Fidelity.ErrorPair(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = bucket,
                Key = "sealed/parts.bin",
                ServerSideEncryptionCustomerMethod = aes128,
                ServerSideEncryptionCustomerProvidedKey = keyB64,
            }),
            Unexpected);
        Ensure(got == Unsupported, $"a multipart start naming AES128 answered {S3Fidelity.Repr(got)}, expected {Py.Repr(Unsupported)}");
        var pending = (await S3Fidelity.OpenUploads(s3, bucket)).Keys.ToList();
        Ensure(pending.Count == 0, $"the refused multipart start left uploads for {Py.Repr(pending)}");

        using var read = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = key,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = keyB64,
        });
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.AsSpan().SequenceEqual(original), $"the object now holds {Py.Repr(body)}, expected the first write {Py.Repr(original)}");
        Ensure(
            read.ServerSideEncryptionCustomerMethod?.Value == "AES256",
            $"the object reports SSECustomerAlgorithm {Py.Repr(read.ServerSideEncryptionCustomerMethod?.Value)}, expected 'AES256'");
        Ensure(
            read.ServerSideEncryptionCustomerProvidedKeyMD5 == keyMd5,
            "the object's SSECustomerKeyMD5 does not match the MD5 of the key it was written with");
    }
}
