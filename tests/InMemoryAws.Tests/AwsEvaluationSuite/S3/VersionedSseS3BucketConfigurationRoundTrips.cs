// Translated from behavioral/s3/check_versioned_sse_s3_bucket_configuration_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versioned-sse-s3-bucket-configuration-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionedSseS3BucketConfigurationRoundTrips
{
    private const string Key = "documents/sample.txt";

    /// <summary>
    /// BucketKeyEnabled round-trips on a plain AES256 default-encryption rule, set independently of
    /// SSEAlgorithm, yet never surfaces on an object written under that default: only AES256 does.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucket-key.html
    /// </summary>
    [Test]
    [DisplayName("s3.versioned-sse-s3-bucket-configuration-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);

        var validDefault = new Dictionary<string, object?> { ["SSEAlgorithm"] = "AES256" };
        await S3SseInv.SetDefault(s3, bucket, "AES256");
        var rules = await Rules(s3, bucket);
        Ensure(
            Py.Equal(rules, new[] { Want(validDefault, false) }),
            $"a plain AES256 rule must read back with no KMS key, BucketKeyEnabled=False and SSE-C blocked; got {Py.Repr(rules)}");

        await S3SseInv.SetDefault(s3, bucket, "AES256", bucketKey: true);
        var keyed = await Rules(s3, bucket);
        Ensure(Py.Equal(keyed, new[] { Want(validDefault, true) }), $"BucketKeyEnabled must be independently settable on an AES256 rule; got {Py.Repr(keyed)}");

        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "Hello world!!." });
        Ensure(
            put.ServerSideEncryptionMethod?.Value == "AES256",
            $"the bucket default must apply to a put that names no encryption; got {Py.Repr(put.ServerSideEncryptionMethod?.Value)}");
        Ensure(put.VersionId is not null and not "null", $"a put on a versioning-enabled bucket must mint a real VersionId; got {Py.Repr(put.VersionId)}");
        Ensure(
            put.BucketKeyEnabled is null && put.ServerSideEncryptionKeyManagementServiceKeyId is null,
            $"PutObject must not surface the bucket-key flag or a KMS key id for an AES256 write; got BucketKeyEnabled={Py.Repr(put.BucketKeyEnabled)}, SSEKMSKeyId={Py.Repr(put.ServerSideEncryptionKeyManagementServiceKeyId)}");
        var head = await S3Fidelity.HeadObject(s3, bucket, Key);
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"HeadObject reports ServerSideEncryption={Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        Ensure(head.VersionId == put.VersionId, $"HeadObject reports version {Py.Repr(head.VersionId)}, the put minted {Py.Repr(put.VersionId)}");
        Ensure(
            head.BucketKeyEnabled is null && head.ServerSideEncryptionKeyManagementServiceKeyId is null,
            $"HeadObject must not surface the bucket-key flag or a KMS key id for an AES256 write; got BucketKeyEnabled={Py.Repr(head.BucketKeyEnabled)}, SSEKMSKeyId={Py.Repr(head.ServerSideEncryptionKeyManagementServiceKeyId)}");
    }

    private static Dictionary<string, object?> Want(Dictionary<string, object?> byDefault, bool bucketKey) => new()
    {
        ["ApplyServerSideEncryptionByDefault"] = byDefault,
        ["BucketKeyEnabled"] = bucketKey,
        ["BlockedEncryptionTypes"] = new Dictionary<string, object?> { ["EncryptionType"] = new List<object?> { "SSE-C" } },
    };

    private static async Task<List<Dictionary<string, object?>>> Rules(IAmazonS3 s3, string bucket) =>
        [.. ((await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration?.ServerSideEncryptionRules ?? []).Select(S3SseInv.Rule)];
}
