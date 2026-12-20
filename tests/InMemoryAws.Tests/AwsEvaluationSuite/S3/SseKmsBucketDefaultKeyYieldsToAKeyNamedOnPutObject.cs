// Translated from behavioral/s3/check_sse_kms_bucket_default_key_yields_to_a_key_named_on_put_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sse-kms-bucket-default-key-yields-to-a-key-named-on-put-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseKmsBucketDefaultKeyYieldsToAKeyNamedOnPutObject
{
    private const string Check = "sse-kms-bucket-default-key-yields-to-a-key-named-on-put-object";

    /// <summary>
    /// GetBucketEncryption returns the SSE-KMS key and bucket key PutBucketEncryption set; a header-free
    /// upload is stored under that key, while an upload naming another key is stored under the named key
    /// with the bucket's S3 Bucket Key setting, and the bucket default is left as it was.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucket-encryption.html
    /// </summary>
    [Test]
    [DisplayName("s3.sse-kms-bucket-default-key-yields-to-a-key-named-on-put-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var defaultKey = Key(ctx, "default");
        var namedKey = Key(ctx, "named");
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ssek-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault
                        {
                            ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AWSKMS,
                            ServerSideEncryptionKeyManagementServiceKeyId = defaultKey,
                        },
                        BucketKeyEnabled = true,
                    },
                ],
            },
        });

        async Task<ServerSideEncryptionRule> DefaultRule()
        {
            var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
            Ensure(rules.Count == 1, $"GetBucketEncryption returned {rules.Count} rules, expected 1");
            return rules[0];
        }

        var rule = await DefaultRule();
        var byDefault = rule.ServerSideEncryptionByDefault;
        Ensure(byDefault?.ServerSideEncryptionAlgorithm?.Value == "aws:kms", $"the default algorithm read {RuleRepr(rule)}");
        Ensure(byDefault?.ServerSideEncryptionKeyManagementServiceKeyId == defaultKey, "the default KMS key did not read back as the ARN put");
        Ensure(rule.BucketKeyEnabled == true, $"BucketKeyEnabled read {Py.Repr(rule.BucketKeyEnabled)}");

        var plain = "written without encryption headers"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "plain.bin", InputStream = new MemoryStream(plain) });
        var plainSse = await Sse(s3, bucket, "plain.bin");
        Ensure(
            plainSse == ("aws:kms", defaultKey, true),
            $"a header-free upload is stored as (algorithm, key is default, bucket key) = {Py.Repr((plainSse.Algorithm, plainSse.KeyId == defaultKey, plainSse.BucketKey))}");

        var named = "written naming another key"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "named.bin",
            InputStream = new MemoryStream(named),
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
            ServerSideEncryptionKeyManagementServiceKeyId = namedKey,
        });
        var namedSse = await Sse(s3, bucket, "named.bin");
        Ensure(
            namedSse == ("aws:kms", namedKey, true),
            $"an upload naming a key is stored as (algorithm, key is named, key is default, bucket key) = {Py.Repr((namedSse.Algorithm, namedSse.KeyId == namedKey, namedSse.KeyId == defaultKey, namedSse.BucketKey))}");
        Ensure((await S3Fidelity.GetBytes(s3, bucket, "plain.bin")).SequenceEqual(plain), "plain.bin did not read back");
        Ensure((await S3Fidelity.GetBytes(s3, bucket, "named.bin")).SequenceEqual(named), "named.bin did not read back");

        var after = await DefaultRule();
        Ensure(RuleRepr(after) == RuleRepr(rule), $"the bucket default changed after an upload naming its own key: {RuleRepr(after)}");
    }

    /// <summary>
    /// <c>_key(ctx, kms, label)</c>: the check creates a symmetric KMS key of its own only to name it in
    /// S3 requests; the cloud models no KMS, so a well-formed key ARN stands in for it.
    /// </summary>
    private static string Key(FidelityContext ctx, string label)
    {
        var arn = S3Fidelity.KmsKeyArn(ctx);
        Ensure(
            Regex.IsMatch(arn, $"^arn:aws[a-z-]*:kms:{ctx.Region}:{ctx.Account}:key/[0-9a-f-]{{36}}$"),
            $"CreateKey ({label}) returned an ARN that is not a key of this account and Region");
        return arn;
    }

    /// <summary><c>_sse(head)</c>: (ServerSideEncryption, SSEKMSKeyId, BucketKeyEnabled) of HeadObject.</summary>
    private static async Task<(string? Algorithm, string? KeyId, bool? BucketKey)> Sse(AmazonS3Client s3, string bucket, string key)
    {
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key });
        return (head.ServerSideEncryptionMethod?.Value, head.ServerSideEncryptionKeyManagementServiceKeyId, head.BucketKeyEnabled);
    }

    private static string RuleRepr(ServerSideEncryptionRule rule) =>
        $"{{'ApplyServerSideEncryptionByDefault': {{'SSEAlgorithm': {Py.Repr(rule.ServerSideEncryptionByDefault?.ServerSideEncryptionAlgorithm?.Value)}, "
        + $"'KMSMasterKeyID': {Py.Repr(rule.ServerSideEncryptionByDefault?.ServerSideEncryptionKeyManagementServiceKeyId)}}}, "
        + $"'BucketKeyEnabled': {Py.Repr(rule.BucketKeyEnabled)}}}";
}
