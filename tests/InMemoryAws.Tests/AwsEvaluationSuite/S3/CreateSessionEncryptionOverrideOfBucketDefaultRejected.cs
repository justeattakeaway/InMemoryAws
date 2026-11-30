// Translated from behavioral/s3/check_create_session_encryption_override_of_bucket_default_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-session-encryption-override-of-bucket-default-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateSessionEncryptionOverrideOfBucketDefaultRejected
{
    /// <summary>
    /// CreateSession naming an encryption other than the bucket's SSE-S3 default is refused,
    /// while one naming AES256 succeeds and objects written in a session stay AES256.
    /// </summary>
    [Test]
    [DisplayName("s3.create-session-encryption-override-of-bucket-default-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var plain = ctx.S3Control;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-sessenc");

        var control = await plain.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AES256 });
        Ensure(control.ServerSideEncryption?.Value == "AES256", $"CreateSession naming AES256 reported {Py.Repr(control.ServerSideEncryption?.Value)}");

        var got = await S3Fidelity.ClientError(
            () => plain.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AWSKMS }),
            "expected a refusal, but the call succeeded");
        var expected = (
            "InvalidRequest",
            "Default Server Side Encryption of Bucket does not specify KMS but request header specifies KMS.");
        Ensure(got == expected, $"CreateSession naming aws:kms: expected {S3Fidelity.Repr(expected)}, got {S3Fidelity.Repr(got)}");

        // The refused override leaves the bucket default as it was.
        var algorithms = (await S3Fidelity.DefaultEncryptionRules(plain, bucket)).Select(r => r.Algorithm).ToList();
        Ensure(algorithms.SequenceEqual(["AES256"]), $"bucket default encryption became {Py.Repr(algorithms)}");

        // A session the SDK opens from the bucket default still writes SSE-S3 objects.
        const string key = "session-written.txt";
        var body = "written through a session that follows the bucket default"u8.ToArray();
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        Ensure(put.ServerSideEncryptionMethod?.Value == "AES256", $"PutObject reported {Py.Repr(put.ServerSideEncryptionMethod?.Value)}, expected 'AES256'");
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"HeadObject reported {Py.Repr(head.ServerSideEncryptionMethod?.Value)}, expected 'AES256'");
        Ensure(head.ContentLength == body.Length, $"HeadObject ContentLength {head.ContentLength}, expected {body.Length}");
    }
}
