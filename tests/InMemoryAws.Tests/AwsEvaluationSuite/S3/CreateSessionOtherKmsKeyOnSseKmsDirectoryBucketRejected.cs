// Translated from behavioral/s3/check_create_session_other_kms_key_on_sse_kms_directory_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-session-other-kms-key-on-sse-kms-directory-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateSessionOtherKmsKeyOnSseKmsDirectoryBucketRejected
{
    /// <summary>
    /// A directory bucket is placed in one Availability Zone, named by its AZ ID; these are the zone IDs
    /// that serve directory buckets in each Region, so the literals are Region data, not a pinned Region.
    /// </summary>
    private static readonly Dictionary<string, string[]> ZoneIdsByRegion = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    private static readonly (string, string) OtherKey = (
        "InvalidRequest",
        "After an AWS KMS key has been specified for default encryption on a directory bucket, " +
        "you can’t change the bucket’s default encryption to use a different KMS key");

    private static readonly (string, string) BucketKeyOff = (
        "InvalidRequest",
        "S3 Bucket Keys must be set to true for server-side encryption with AWS KMS (SSE-KMS).");

    /// <summary>
    /// On an SSE-KMS directory bucket CreateSession accepts only the bucket's own key with Bucket Keys
    /// on: another key or BucketKeyEnabled=false is refused, and objects stay under the bucket's key.
    /// </summary>
    [Test]
    [DisplayName("s3.create-session-other-kms-key-on-sse-kms-directory-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var control = ctx.S3Control;
        var data = ctx.S3;
        var bucketKey = S3Fidelity.KmsKeyArn(ctx);
        var otherKey = S3Fidelity.KmsKeyArn(ctx);
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(
            ctx, control, FidelityContext.UniqueName("sim2real-cok-").ToLowerInvariant().TrimEnd('-'), ZoneIdsByRegion.GetValueOrDefault(ctx.Region, []));

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, bucketKey);

        var granted = await data.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AWSKMS, SSEKMSKeyId = bucketKey });
        Ensure(
            (granted.ServerSideEncryption?.Value, granted.SSEKMSKeyId, granted.BucketKeyEnabled) == ("aws:kms", bucketKey, true),
            $"a session naming the bucket's key reported {Py.Repr(granted.ServerSideEncryption?.Value)}, " +
            $"key matches={Py.Repr(granted.SSEKMSKeyId == bucketKey)}, bucket key {Py.Repr(granted.BucketKeyEnabled)}");

        var got = await S3Fidelity.ClientError(
            () => data.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AWSKMS, SSEKMSKeyId = otherKey }),
            "the session request was expected to be refused but succeeded");
        Ensure(got == OtherKey, $"a session naming a different KMS key answered {S3Fidelity.Repr(got)}");

        got = await S3Fidelity.ClientError(
            () => data.CreateSessionAsync(new CreateSessionRequest
            {
                BucketName = bucket,
                ServerSideEncryption = ServerSideEncryptionMethod.AWSKMS,
                SSEKMSKeyId = bucketKey,
                BucketKeyEnabled = false,
            }),
            "the session request was expected to be refused but succeeded");
        Ensure(got == BucketKeyOff, $"a session turning Bucket Keys off answered {S3Fidelity.Repr(got)}");

        var keys = (await S3Fidelity.DefaultEncryptionRules(control, bucket)).Select(r => r.KmsKeyId).ToList();
        Ensure(keys.SequenceEqual([bucketKey]), $"the bucket default names {keys.Count} key(s), matching={Py.Repr(keys.SequenceEqual([bucketKey]))}");

        const string key = "vault/record.json";
        var body = """{"record": 1}"""u8.ToArray();
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        var head = await data.GetObjectMetadataAsync(bucket, key);
        Ensure(
            (head.ServerSideEncryptionMethod?.Value, head.ServerSideEncryptionKeyManagementServiceKeyId) == ("aws:kms", bucketKey),
            $"the object is stored with {Py.Repr(head.ServerSideEncryptionMethod?.Value)}, under the bucket's key={Py.Repr(head.ServerSideEncryptionKeyManagementServiceKeyId == bucketKey)}");
        var read = await S3Fidelity.GetBytes(data, bucket, key);
        Ensure(read.SequenceEqual(body), $"the object read back {Py.Repr(read)}, expected {Py.Repr(body)}");
    }
}
