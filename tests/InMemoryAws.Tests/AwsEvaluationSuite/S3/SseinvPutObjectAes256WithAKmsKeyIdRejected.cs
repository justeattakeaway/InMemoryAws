// Translated from behavioral/s3/check_sseinv_put_object_aes256_with_a_kms_key_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sseinv-put-object-aes256-with-a-kms-key-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseinvPutObjectAes256WithAKmsKeyIdRejected
{
    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string KeyWithAesMsg = "Server Side Encryption with AWS KMS managed key requires HTTP header x-amz-server-side-encryption : aws:kms";

    /// <summary>
    /// A PutObject asking for AES256 while naming a KMS key id is InvalidArgument; nothing is stored,
    /// while the same body with only the AES256 header lands as an SSE-S3 object.
    /// </summary>
    [Test]
    [DisplayName("s3.sseinv-put-object-aes256-with-a-kms-key-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3SseInv.Bucket(ctx, FidelityContext.UniqueName("sim2real-sseinv-hdrmix-"));

        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = "refused.txt",
                ContentBody = "x",
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
                ServerSideEncryptionKeyManagementServiceKeyId = "alias/aws/s3",
            }),
            "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(code == "InvalidArgument", $"AES256 with an SSEKMSKeyId must be InvalidArgument, got {Py.Repr(code)}");
        Ensure(message == KeyWithAesMsg, $"the InvalidArgument refusal must carry the exact message {Py.Repr(KeyWithAesMsg)}; got {Py.Repr(message)}");
        Ensure((await S3CoreFidelity.ListAllKeys(s3, bucket)).Count == 0, "the refused write left an object behind");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "accepted.txt", ContentBody = "y", ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256 });
        var head = await S3Fidelity.HeadObject(s3, bucket, "accepted.txt");
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"the control write reported ServerSideEncryption={Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket);
        Ensure(listed.SequenceEqual(["accepted.txt"]), $"the bucket lists {Py.Repr(listed)}");
    }
}
