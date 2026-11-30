// Translated from behavioral/s3/check_create_session_encryption_override_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-session-encryption-override-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateSessionEncryptionOverrideRejected
{
    /// <summary>Zone IDs are physical and the same in every account; S3 Express One Zone serves these.</summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["eu-central-1"] = ["euc1-az1", "euc1-az2"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    /// <summary>
    /// CreateSession on a directory bucket whose default encryption is SSE-S3 refuses a request to
    /// override it with SSE-KMS; the bucket default and the encryption of new objects stay SSE-S3.
    /// </summary>
    [Test]
    [DisplayName("s3.create-session-encryption-override-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var control = ctx.S3Control;
        var data = ctx.S3;
        var key = S3Fidelity.KmsKeyArn(ctx);
        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones), $"no S3 Express One Zone zone IDs listed for {Py.Repr(ctx.Region)}");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, FidelityContext.UniqueName("sim2real-sessenc-"), zones);

        var plain = await data.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket });
        Ensure(plain.ServerSideEncryption?.Value == "AES256", $"a session with no encryption settings reported {Py.Repr(plain.ServerSideEncryption?.Value)}");

        var got = await S3Fidelity.ClientError(
            () => data.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AWSKMS, SSEKMSKeyId = key }),
            "the call was accepted");
        Ensure(
            got == ("InvalidRequest", "Default Server Side Encryption of Bucket does not specify KMS but request header specifies KMS."),
            $"the SSE-KMS override answered {S3Fidelity.Repr(got)}");

        var algorithms = (await S3Fidelity.DefaultEncryptionRules(control, bucket)).Select(r => r.Algorithm).ToList();
        Ensure(algorithms.SequenceEqual(["AES256"]), $"after the refused override the bucket default is {Py.Repr(algorithms)}");

        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after-refusal.txt", ContentBody = "session-default" });
        var head = await data.GetObjectMetadataAsync(bucket, "after-refusal.txt");
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"an object written after the refused override is {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        Ensure(head.ServerSideEncryptionKeyManagementServiceKeyId is null, "an object written after the refused override names a KMS key");
    }
}
