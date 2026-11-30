// Translated from behavioral/s3/check_create_session_encryption_context_other_than_bucket_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-session-encryption-context-other-than-bucket-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateSessionEncryptionContextOtherThanBucketArnRejected
{
    private static readonly Dictionary<string, string[]> Zones = new(StringComparer.Ordinal) { ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"] };

    private const string ContextKey = "aws:s3express:arn";

    /// <summary>
    /// CreateSession on an SSE-KMS directory bucket accepts an explicit encryption context only when
    /// it is the bucket's ARN; any other ARN is refused, and the bucket-ARN session writes with the key.
    /// </summary>
    [Test]
    [DisplayName("s3.create-session-encryption-context-other-than-bucket-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var control = ctx.S3Control;
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        Ensure(Zones.TryGetValue(ctx.Region, out var zones), $"no directory bucket zone is listed for region {Py.Repr(ctx.Region)}");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, FidelityContext.UniqueName("sim2real-sessctx-").ToLowerInvariant().TrimEnd('-'), zones);
        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, keyArn);
        var partition = keyArn.Split(':')[1];
        var bucketArn = $"arn:{partition}:s3express:{ctx.Region}:{ctx.Account}:bucket/{bucket}";
        var otherName = new System.Text.RegularExpressions.Regex("sim2real-sessctx-").Replace(bucket, "sim2real-sessctx-other-", 1);
        var otherArn = $"arn:{partition}:s3express:{ctx.Region}:{ctx.Account}:bucket/{otherName}";

        Task<CreateSessionResponse> Session(string arn) => control.CreateSessionAsync(new CreateSessionRequest
        {
            BucketName = bucket,
            ServerSideEncryption = ServerSideEncryptionMethod.AWSKMS,
            SSEKMSKeyId = keyArn,
            SSEKMSEncryptionContext = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { [ContextKey] = arn }))),
        });

        var granted = await Session(bucketArn);
        var creds = granted.Credentials;
        Ensure(
            !string.IsNullOrEmpty(creds?.AccessKeyId) && !string.IsNullOrEmpty(creds.SessionToken),
            "the bucket-ARN context session carried no credentials");
        Ensure(granted.ServerSideEncryption?.Value == "aws:kms", $"the session reported ServerSideEncryption {Py.Repr(granted.ServerSideEncryption?.Value)}");
        Ensure(granted.SSEKMSKeyId == keyArn, "the session reported a different SSEKMSKeyId");

        var refused = await S3Fidelity.ClientError(() => Session(otherArn), "expected CreateSession to be refused, it returned a success");
        var expected = ("InvalidRequest", "The SSE-KMS for this bucket only accepts bucket_ARN as the encryption context value.");
        Ensure(refused == expected, $"a context naming another bucket's ARN answered {S3Fidelity.Repr(refused)}, expected {S3Fidelity.Repr(expected)}");

        // Sign the Zonal calls with the granted session itself: its token travels as the
        // x-amz-s3session-token header, added before signing so the signature covers it.
        var (zonal, _) = S3Fidelity.SessionClient(ctx, granted);

        var body = "zonal payload under the bucket key"u8.ToArray();
        await zonal.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "ctx/object.bin", InputStream = new MemoryStream(body) });
        var head = await zonal.GetObjectMetadataAsync(bucket, "ctx/object.bin");
        Ensure(head.ServerSideEncryptionMethod?.Value == "aws:kms", $"the object was stored with {Py.Repr(head.ServerSideEncryptionMethod?.Value)}, expected aws:kms");
        Ensure(head.ServerSideEncryptionKeyManagementServiceKeyId == keyArn, "the object names a different KMS key");
        var got = await S3Fidelity.GetBytes(zonal, bucket, "ctx/object.bin");
        Ensure(got.SequenceEqual(body), $"the object read back as {Py.Repr(got)}, expected {Py.Repr(body)}");
    }
}
