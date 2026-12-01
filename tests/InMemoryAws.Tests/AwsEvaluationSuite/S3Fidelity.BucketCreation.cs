using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the bucket-creation checks share: their CreateBucket requests, HeadBucket probes and cleanups.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>s3.create_bucket(Bucket=name, CreateBucketConfiguration={"LocationConstraint": ctx.region, ...})</c>:
    /// a CreateBucket request for <paramref name="region"/> (the check's by default), with the
    /// configuration's <c>LocationConstraint</c> left out in <c>us-east-1</c> unless
    /// <paramref name="alwaysLocate"/> is set (a check that always sends it).
    /// </summary>
    public static PutBucketRequest CreateBucketRequest(FidelityContext ctx, string name, bool alwaysLocate = false, string? region = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        region ??= ctx.Region;
        var request = new PutBucketRequest { BucketName = name, UseClientRegion = false };
        if (alwaysLocate || region != "us-east-1")
        {
            request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(region) };
        }

        return request;
    }

    /// <summary>
    /// The checks' <c>_head_status(s3, bucket)</c>: HeadBucket's HTTP status, a refusal's included.
    /// </summary>
    public static async Task<int> HeadBucketStatus(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var (response, error) = await FidelityContext.Capture(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        return error is null ? (int)response!.HttpStatusCode : (int)error.StatusCode;
    }

    /// <summary>
    /// The checks' <c>_drop_bucket(s3, bucket)</c> for a bucket that may never have been made: empties
    /// and deletes it as <see cref="EmptyAndDelete"/> does, and also ignores a name the SDK can't
    /// address or S3 calls invalid (<c>InvalidBucketName</c>), since a refused name was never created.
    /// </summary>
    public static async Task DropBucketIfCreated(IAmazonS3 s3, string bucket)
    {
        try
        {
            await EmptyAndDelete(s3, bucket);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "InvalidBucketName")
        {
        }
        catch (AmazonClientException)
        {
        }
    }

    /// <summary>
    /// <c>{t["Key"]: t["Value"] for t in s3.get_bucket_tagging(Bucket=bucket)["TagSet"]}</c>.
    /// </summary>
    public static async Task<Dictionary<string, object?>> BucketTags(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var tags = (await s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket })).TagSet ?? [];
        return tags.ToDictionary(t => t.Key, t => (object?)t.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// <c>s3.get_bucket_location(Bucket=bucket).get("LocationConstraint")</c>: the bucket's region,
    /// or <c>None</c> for <c>us-east-1</c>, which S3 answers with an empty constraint.
    /// </summary>
    public static async Task<string?> BucketLocation(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var value = (await s3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = bucket })).Location?.Value;
        return string.IsNullOrEmpty(value) ? null : value;
    }
}

/// <summary>What the Object Lock configuration checks share.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// The Object Lock checks' <c>_lock_bucket(ctx, s3)</c>: a new, empty bucket created with Object
    /// Lock enabled and tagged <c>sim2real</c>, deleted at cleanup (a bucket already gone is fine).
    /// </summary>
    public static async Task<string> TaggedObjectLockBucket(FidelityContext ctx, string prefix, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        var name = FidelityContext.UniqueName(prefix);
        var request = CreateBucketRequest(ctx, name);
        request.ObjectLockEnabledForBucket = true;
        await s3.PutBucketAsync(request);
        ctx.OnCleanup(() => EmptyAndDelete(s3, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = check }] });
        return name;
    }

    /// <summary>
    /// <c>s3.put_object_lock_configuration(Bucket=..., ObjectLockConfiguration={"ObjectLockEnabled":
    /// "Enabled", "Rule": {"DefaultRetention": {"Mode": mode, "Days": days, "Years": years}}})</c>.
    /// </summary>
    public static Task<PutObjectLockConfigurationResponse> PutDefaultRetention(IAmazonS3 s3, string bucket, string mode, int? days = null, int? years = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutObjectLockConfigurationAsync(new PutObjectLockConfigurationRequest
        {
            BucketName = bucket,
            ObjectLockConfiguration = new ObjectLockConfiguration
            {
                ObjectLockEnabled = ObjectLockEnabled.Enabled,
                Rule = new ObjectLockRule { DefaultRetention = new DefaultRetention { Mode = mode, Days = days, Years = years } },
            },
        });
    }

    /// <summary>
    /// <c>s3.get_object_lock_configuration(Bucket=bucket)["ObjectLockConfiguration"].get("Rule", {}).get("DefaultRetention")</c>,
    /// as the dict boto3 parses: <c>Mode</c>, <c>Days</c> and <c>Years</c>, each only when present.
    /// </summary>
    public static async Task<Dictionary<string, object?>?> DefaultRetentionDict(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var configuration = (await s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket })).ObjectLockConfiguration;
        if (configuration?.Rule?.DefaultRetention is not { } retention)
        {
            return null;
        }

        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (retention.Mode?.Value is { } mode)
        {
            dict["Mode"] = mode;
        }

        if (retention.Days is { } days)
        {
            dict["Days"] = days;
        }

        if (retention.Years is { } years)
        {
            dict["Years"] = years;
        }

        return dict;
    }
}
