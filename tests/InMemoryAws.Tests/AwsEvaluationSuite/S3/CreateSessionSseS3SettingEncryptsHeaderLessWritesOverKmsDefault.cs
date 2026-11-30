// Translated from behavioral/s3/check_create_session_sse_s3_setting_encrypts_header_less_writes_over_kms_default.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-session-sse-s3-setting-encrypts-header-less-writes-over-kms-default</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateSessionSseS3SettingEncryptsHeaderLessWritesOverKmsDefault
{
    private static readonly string[] ExpressZones = ["usw2-az1", "usw2-az3", "usw2-az4"];

    /// <summary>
    /// A session created with SSE-S3 encrypts header-less writes with SSE-S3 even though the
    /// bucket defaults to SSE-KMS, while a session created without settings uses the bucket's key.
    /// </summary>
    [Test]
    [DisplayName("s3.create-session-sse-s3-setting-encrypts-header-less-writes-over-kms-default")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var ctl = ctx.S3Control;
        var defaultS3 = ctx.S3;
        var keyArn = S3Fidelity.KmsKeyArn(ctx);

        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, ctl, FidelityContext.UniqueName("sim2real-sse-"), ExpressZones);
        await S3Fidelity.PutKmsDefaultEncryption(ctl, bucket, keyArn);

        var plain = await defaultS3.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket });
        Ensure(
            (plain.ServerSideEncryption?.Value, plain.SSEKMSKeyId) == ("aws:kms", keyArn),
            "a session without settings should carry the bucket default (aws:kms, its key); got " +
            $"{Py.Repr(plain.ServerSideEncryption?.Value)} with a key id equal to it: {Py.Repr(plain.SSEKMSKeyId == keyArn)}");

        // A client of its own whose every CreateSession, the SDK's own included, asks for SSE-S3; the
        // default client keeps its own sessions. The SDK's session cache is swapped for one that signs
        // with the session the check's own CreateSession asked for, as each of those would be.
        var chosen = await defaultS3.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AES256 });
        var (sseS3, _) = S3Fidelity.SessionClient(ctx, chosen);
        Ensure(chosen.ServerSideEncryption?.Value == "AES256", $"a session requested with AES256 reported {Py.Repr(chosen.ServerSideEncryption?.Value)}");
        Ensure(chosen.SSEKMSKeyId is null, "an SSE-S3 session still names a KMS key");

        await defaultS3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "by-default-session", ContentBody = "kms-protected" });
        await sseS3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "by-sse-s3-session", ContentBody = "s3-protected" });

        var kmsHead = await defaultS3.GetObjectMetadataAsync(bucket, "by-default-session");
        Ensure(
            (kmsHead.ServerSideEncryptionMethod?.Value, kmsHead.ServerSideEncryptionKeyManagementServiceKeyId) == ("aws:kms", keyArn),
            $"the default-session object is encrypted with {Py.Repr(kmsHead.ServerSideEncryptionMethod?.Value)}, expected aws:kms under the bucket's key");

        var s3Head = await defaultS3.GetObjectMetadataAsync(bucket, "by-sse-s3-session");
        Ensure(
            s3Head.ServerSideEncryptionMethod?.Value == "AES256",
            $"the object written in the SSE-S3 session is encrypted with {Py.Repr(s3Head.ServerSideEncryptionMethod?.Value)}, expected AES256 from the session");
        Ensure(s3Head.ServerSideEncryptionKeyManagementServiceKeyId is null, "the SSE-S3 session's object reports a KMS key");

        var body = await S3Fidelity.GetBytes(defaultS3, bucket, "by-sse-s3-session");
        Ensure(body.SequenceEqual("s3-protected"u8.ToArray()), $"reading the SSE-S3 object back returned {Py.Repr(body)}");
    }
}
