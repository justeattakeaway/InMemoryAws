// Translated from behavioral/s3/check_get_part_of_an_sse_c_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-of-an-sse-c-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartOfAnSseCUploadRejected
{
    private const string Check = "get-part-of-an-sse-c-upload-rejected";

    private static readonly (string? Code, string? Message) SseCRefusal = (
        "InvalidRequest",
        "Server-side encryption with customer-provided keys (SSE-C) is not supported for this operation.");

    /// <summary><c>_upload_token</c>: asserts an upload id is an opaque token sent back in the query string: non-empty, no whitespace.</summary>
    private static void UploadToken(string? uploadId, string what) =>
        Ensure(
            !string.IsNullOrEmpty(uploadId) && !uploadId.Any(char.IsWhiteSpace),
            $"CreateMultipartUpload of the {what} returned an upload id that is not a token: {Py.Repr(uploadId)}");

    /// <summary>
    /// GetPart does not serve a part of an upload encrypted with a customer-provided key, while
    /// the same request on an SSE-S3 upload in the same bucket returns the part's bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_GetPart.html
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-of-an-sse-c-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpssec-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        // A new general purpose bucket blocks SSE-C writes until its encryption rule unblocks them.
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

        // 32 hex characters are the 256-bit key; boto3 base64-encodes them and adds their MD5.
        var secret = Encoding.ASCII.GetBytes(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
        var secretB64 = S3Fidelity.B64(secret);
        var secretMd5 = S3Fidelity.B64(S3Fidelity.Md5(secret));
        const string sealedKey = "vault/sealed-chunk.bin";
        const string openKey = "vault/open-chunk.bin";
        var sealedBody = "sealed chunk payload"u8.ToArray();
        var openBody = "open chunk payload"u8.ToArray();

        var sealedId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = sealedKey,
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = secretB64,
            ServerSideEncryptionCustomerProvidedKeyMD5 = secretMd5,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, sealedKey, sealedId));
        UploadToken(sealedId, "SSE-C upload");
        var sealedPart = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = sealedKey,
            UploadId = sealedId,
            PartNumber = 1,
            InputStream = new MemoryStream(sealedBody),
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = secretB64,
            ServerSideEncryptionCustomerProvidedKeyMD5 = secretMd5,
        });
        Ensure(sealedPart.SSECustomerAlgorithm == "AES256", $"the sealed part was stored with {Py.Repr(sealedPart.SSECustomerAlgorithm)}");

        var openId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = openKey })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, openKey, openId));
        UploadToken(openId, "SSE-S3 upload");
        Ensure(openId != sealedId, "two open uploads were given the same upload id");
        await S3Fidelity.UploadPartETag(s3, bucket, openKey, openId, 1, openBody);

        var (control, controlBytes) = await S3Fidelity.GetPart(s3, bucket, openKey, openId, 1);
        Ensure(controlBytes.SequenceEqual(openBody), $"the SSE-S3 upload's part read back {Py.Repr(controlBytes)}");
        Ensure(control.ServerSideEncryption?.Value == "AES256", $"the SSE-S3 part reported encryption {Py.Repr(control.ServerSideEncryption?.Value)}");

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.GetPart(s3, bucket, sealedKey, sealedId, 1), "the call was expected to be refused but returned a part");
        Ensure(got == SseCRefusal, $"GetPart of the SSE-C upload answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(SseCRefusal)}");

        var listed = await s3.ListPartsAsync(new ListPartsRequest
        {
            BucketName = bucket,
            Key = sealedKey,
            UploadId = sealedId,
            SSECustomerAlgorithm = "AES256",
            SSECustomerKey = secretB64,
            SSECustomerKeyMD5 = secretMd5,
        });
        var sizes = (listed.Parts ?? []).Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(sizes.SequenceEqual([(1, sealedBody.Length)]), $"after the refused read the sealed upload lists parts {Py.Repr(sizes)}");
    }
}
