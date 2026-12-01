// Translated from behavioral/s3/check_sseinv_kms_master_key_id_with_an_aes256_default_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sseinv-kms-master-key-id-with-an-aes256-default-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseinvKmsMasterKeyIdWithAnAes256DefaultRejected
{
    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string KeyWithAesMsg = "a KMSMasterKeyID is not applicable if the default sse algorithm is not aws:kms or aws:kms:dsse";

    /// <summary>
    /// An AES256 default that also names a KMS key id is InvalidArgument and leaves the
    /// stored rule unchanged, while the same key id is accepted beside aws:kms.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketEncryption.html
    /// </summary>
    /// <remarks>The check creates a KMS key only to name its ARN; the cloud models no KMS, so a stand-in ARN names it.</remarks>
    [Test]
    [DisplayName("s3.sseinv-kms-master-key-id-with-an-aes256-default-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3SseInv.Bucket(ctx, FidelityContext.UniqueName("sim2real-sseinv-mix-"));

        var keyArn = S3Fidelity.KmsKeyArn(ctx);

        // positive control: the key id is accepted beside aws:kms
        await S3SseInv.SetDefault(s3, bucket, "aws:kms", keyArn);
        var before = await S3SseInv.DefaultRule(s3, bucket);
        Ensure(
            Py.Equal(before.GetValueOrDefault("ApplyServerSideEncryptionByDefault"), new Dictionary<string, object?> { ["SSEAlgorithm"] = "aws:kms", ["KMSMasterKeyID"] = keyArn }),
            $"control: {Py.Repr(before)}");

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3SseInv.SetDefault(s3, bucket, "AES256", keyArn),
            "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(code == "InvalidArgument", $"a KMSMasterKeyID beside AES256 must be InvalidArgument, got {Py.Repr(code)}");
        Ensure(message == KeyWithAesMsg, $"the InvalidArgument refusal must carry the exact message {Py.Repr(KeyWithAesMsg)}; got {Py.Repr(message)}");
        Ensure(Py.Equal(await S3SseInv.DefaultRule(s3, bucket), before), "the refused put changed the stored rule");
    }
}
