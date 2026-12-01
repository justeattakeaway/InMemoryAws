// Translated from behavioral/s3/check_put_object_directory_bucket_extra_encryption_context_pair_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-directory-bucket-extra-encryption-context-pair-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectDirectoryBucketExtraEncryptionContextPairRejected
{
    private const string ContextKey = "aws:s3express:arn";

    /// <summary>The us-west-2 zones that serve directory buckets.</summary>
    private static readonly Dictionary<string, string[]> Zones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
    };

    /// <summary>
    /// PutObject to an SSE-KMS directory bucket refuses an encryption context holding a pair beside
    /// the bucket ARN and stores nothing; the same upload with the bucket ARN alone is stored under the key.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-directory-bucket-extra-encryption-context-pair-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var control = ctx.S3Control;

        // The check creates a KMS key (kms:CreateKey) only to name it in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for it.
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        if (!Zones.TryGetValue(ctx.Region, out var zones))
        {
            throw Fail($"no directory bucket zone is listed for region {Py.Repr(ctx.Region)}");
        }

        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(
            ctx, control, FidelityContext.UniqueName("sim2real-zonalctx-").ToLowerInvariant().TrimEnd('-'), zones);
        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, keyArn);

        var partition = keyArn.Split(':')[1];
        var bucketArn = $"arn:{partition}:s3express:{ctx.Region}:{ctx.Account}:bucket/{bucket}";
        const string key = "records/ledger.csv";
        var body = "date,amount\n2026-01-01,12\n"u8.ToArray();

        Task<PutObjectResponse> Upload(Dictionary<string, string> pairs) => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
            ServerSideEncryptionKeyManagementServiceKeyId = keyArn,
            ServerSideEncryptionKeyManagementServiceEncryptionContext = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(pairs)),
        });

        var refused = await S3Fidelity.ErrorPair(
            () => Upload(new Dictionary<string, string> { [ContextKey] = bucketArn, ["department"] = "finance" }),
            "expected PutObject to be refused, it returned a success");
        (string?, string?) expected = ("InvalidRequest", "The SSE-KMS for this bucket only accepts bucket_ARN as the encryption context value.");
        Ensure(refused == expected, $"a context with a pair beside the bucket ARN answered {S3Fidelity.Repr(refused)}, expected {S3Fidelity.Repr(expected)}");
        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket);
        Ensure(listed.Count == 0, $"the refused upload left objects behind: {Py.Repr(listed)}");

        var stored = await Upload(new Dictionary<string, string> { [ContextKey] = bucketArn });
        Ensure(stored.ServerSideEncryptionMethod?.Value == "aws:kms", $"the accepted upload reported {Py.Repr(stored.ServerSideEncryptionMethod?.Value)}, expected aws:kms");
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ServerSideEncryptionKeyManagementServiceKeyId == keyArn, "the stored object names a different KMS key");
        var got = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(got.SequenceEqual(body), $"the object read back as {Py.Repr(got)}, expected {Py.Repr(body)}");
    }
}
