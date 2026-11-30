using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the POST Object policy ports share beyond <see cref="PostForm"/>.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>_bucket_post_url(ctx, s3, bucket)</c>: the POST Object target (bucket root, trailing slash): a
    /// presigned PutObject URL with its query and probe key stripped, which suits either addressing style.
    /// </summary>
    public static async Task<string> BucketPostUrl(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(s3);
        const string probeKey = "post-object-endpoint-probe";
        var presigned = await s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = probeKey,
            Verb = HttpVerb.PUT,
            Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(60),
        });
        var bare = WithoutQuery(presigned);
        Ensure(
            bare.EndsWith("/" + probeKey, StringComparison.Ordinal),
            $"cannot derive the bucket URL: the presigned PutObject URL {Py.Repr(bare)} does not end in /{probeKey}");
        return bare[..^probeKey.Length];
    }

    /// <summary>
    /// <c>s3.generate_presigned_post(Bucket=bucket, Key=key, Conditions=conditions, ExpiresIn=expiresIn)</c>:
    /// the form's URL and its fields (<c>key</c> and the SigV4 policy fields), on the check's clock.
    /// </summary>
    public static async Task<(string Url, List<KeyValuePair<string, string>> Fields)> PresignedPost(
        FidelityContext ctx, IAmazonS3 s3, string bucket, string key, int expiresInSeconds = 600, params S3PostCondition[] conditions)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(s3);
        var presigned = await s3.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = bucket,
            Key = key,
            Conditions = [.. conditions],
            Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(expiresInSeconds),
        });
        return (presigned.Url, [.. presigned.Fields]);
    }
}
