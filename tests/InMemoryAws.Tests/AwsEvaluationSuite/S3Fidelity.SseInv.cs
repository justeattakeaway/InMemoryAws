using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>sseinv-*</c> checks' default-encryption helpers: <c>_make_bucket</c>, <c>_default_rule</c>
/// (as the dict botocore returns, so two reads compare as Python compares them) and <c>_set_default</c>.
/// </summary>
public static class S3SseInv
{
    /// <summary>
    /// <c>_make_bucket(ctx, name, region=None)</c>: creates <paramref name="name"/> in the check's region,
    /// emptied and deleted at cleanup.
    /// </summary>
    public static async Task<string> Bucket(FidelityContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, name));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        return name;
    }

    /// <summary>
    /// <c>_default_rule(s3, bucket)</c>: the bucket's one default-encryption rule as botocore returns
    /// it (<c>ApplyServerSideEncryptionByDefault</c>, <c>BucketKeyEnabled</c>,
    /// <c>BlockedEncryptionTypes</c>), asserting there is exactly one.
    /// </summary>
    public static async Task<Dictionary<string, object?>> DefaultRule(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket }))
            .ServerSideEncryptionConfiguration?.ServerSideEncryptionRules ?? [];
        Ensure(rules.Count == 1, $"{bucket} reports {rules.Count} default-encryption rules: {Py.Repr(rules.Select(Rule).ToList())}");
        return Rule(rules[0]);
    }

    /// <summary>A rule as the dict botocore returns: only the members S3 answered.</summary>
    public static Dictionary<string, object?> Rule(ServerSideEncryptionRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (rule.ServerSideEncryptionByDefault is { } byDefault)
        {
            dict["ApplyServerSideEncryptionByDefault"] = ByDefault(byDefault);
        }

        if (rule.BucketKeyEnabled is { } bucketKey)
        {
            dict["BucketKeyEnabled"] = bucketKey;
        }

        if (rule.BlockedEncryptionTypes is { } blocked)
        {
            dict["BlockedEncryptionTypes"] = new Dictionary<string, object?> { ["EncryptionType"] = blocked.EncryptionType?.Select(t => (object?)t.ToString()).ToList() };
        }

        return dict;
    }

    /// <summary><c>rule["ApplyServerSideEncryptionByDefault"]</c> as a dict.</summary>
    public static Dictionary<string, object?> ByDefault(ServerSideEncryptionByDefault byDefault)
    {
        ArgumentNullException.ThrowIfNull(byDefault);
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["SSEAlgorithm"] = byDefault.ServerSideEncryptionAlgorithm?.Value,
        };
        if (byDefault.ServerSideEncryptionKeyManagementServiceKeyId is { } keyId)
        {
            dict["KMSMasterKeyID"] = keyId;
        }

        return dict;
    }

    /// <summary>
    /// <c>_set_default(s3, bucket, algorithm, key_id=None, bucket_key=None)</c>: PutBucketEncryption with
    /// one rule of <paramref name="algorithm"/> (sent as given), naming <paramref name="keyId"/> and
    /// setting <paramref name="bucketKey"/> only when given.
    /// </summary>
    public static Task SetDefault(IAmazonS3 s3, string bucket, string algorithm, string? keyId = null, bool? bucketKey = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var rule = new ServerSideEncryptionRule
        {
            ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault
            {
                ServerSideEncryptionAlgorithm = new ServerSideEncryptionMethod(algorithm),
                ServerSideEncryptionKeyManagementServiceKeyId = keyId,
            },
        };
        if (bucketKey is not null)
        {
            rule.BucketKeyEnabled = bucketKey;
        }

        return s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration { ServerSideEncryptionRules = [rule] },
        });
    }
}
