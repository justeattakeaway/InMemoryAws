// Translated from behavioral/s3/check_dsse_kms_key_id_without_encryption_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.dsse-kms-key-id-without-encryption-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DsseKmsKeyIdWithoutEncryptionHeaderRejected
{
    private const string Dsse = "aws:kms:dsse";

    private static readonly (string, string) NeedsHeader = (
        "InvalidArgument",
        "Server Side Encryption with AWS KMS managed key requires HTTP header x-amz-server-side-encryption : aws:kms");

    /// <summary>
    /// A PutObject carrying a customer key id but no x-amz-server-side-encryption header is refused.
    ///
    /// The key id only selects a key alongside aws:kms:dsse, which the same request then stores under it.
    /// </summary>
    [Test]
    [DisplayName("s3.dsse-kms-key-id-without-encryption-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // kms:CreateKey only names a key for S3 here: the cloud models no KMS, so a well-formed key
        // stands in for it, named by its bare key id as the check names it.
        var (keyId, keyArn) = CustomerKey(ctx);
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dsse-");
        await S3Fidelity.TagBucket(s3, bucket, "dsse-kms-key-id-without-encryption-header-rejected");
        var body = "key id alone selects nothing\n"u8.ToArray();

        var refused = await S3Fidelity.Error(
            () => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = "bare-key-id.bin",
                InputStream = new MemoryStream(body),
                ServerSideEncryptionKeyManagementServiceKeyId = keyId,
            }),
            "the request was expected to be refused but succeeded");
        Ensure(
            (refused.Code, refused.Message) == NeedsHeader,
            $"a key id without the encryption header must be refused {S3Fidelity.Repr(NeedsHeader)}; got {S3Fidelity.Repr((refused.Code, refused.Message))}");
        var missing = await S3Fidelity.HeadError(s3, bucket, "bare-key-id.bin", "the request was expected to be refused but succeeded");
        Ensure(missing.Code == "404", $"the refused PutObject must store nothing; HeadObject answered {S3Fidelity.Repr(missing)}");

        // The legal neighbour: the same key id beside the DSSE-KMS header is accepted and applied.
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "bare-key-id.bin",
            InputStream = new MemoryStream(body),
            ServerSideEncryptionMethod = new ServerSideEncryptionMethod(Dsse),
            ServerSideEncryptionKeyManagementServiceKeyId = keyId,
        });
        var head = await s3.GetObjectMetadataAsync(bucket, "bare-key-id.bin");
        Ensure(
            head.ServerSideEncryptionMethod?.Value == Dsse && head.ServerSideEncryptionKeyManagementServiceKeyId == keyArn,
            $"with the header the object must be stored under {Py.Repr(Dsse)} and the named key; got {Py.Repr(head.ServerSideEncryptionMethod?.Value)}, ARN matches {head.ServerSideEncryptionKeyManagementServiceKeyId == keyArn}");
        var data = await S3Fidelity.GetBytes(s3, bucket, "bare-key-id.bin");
        Ensure(data.SequenceEqual(body), $"GetObject returned {Py.Repr(data)}, not the {body.Length} bytes written");
    }

    /// <summary><c>_customer_key(ctx, kms)</c>'s KeyId and Arn: a symmetric customer managed key in the check's region.</summary>
    internal static (string KeyId, string Arn) CustomerKey(FidelityContext ctx)
    {
        var id = Guid.NewGuid().ToString("D");
        return (id, $"arn:aws:kms:{ctx.Region}:{ctx.Account}:key/{id}");
    }
}
