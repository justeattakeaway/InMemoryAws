using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>bucket-compare</c> scenario family (<c>s3-list-*</c>, <c>s3-head-*</c>, <c>s3-get-*</c>,
/// <c>s3-copy-*</c>, <c>s3-two-bucket-compare-*</c>, ...): two folders seeded with the same 14-byte
/// file (<c>_BODY</c>, <c>_DIR1</c>, <c>_DIR2</c>, <c>_LEAF</c>) in buckets made by <c>_make_bucket</c>,
/// listed with <c>_list_all</c>.
/// </summary>
public static class S3BucketCompare
{
    /// <summary><c>_DIR1</c>.</summary>
    public const string Dir1 = "mydocuments/";

    /// <summary><c>_DIR2</c>.</summary>
    public const string Dir2 = "yourdocuments/";

    /// <summary><c>_LEAF</c>.</summary>
    public const string Leaf = "sample.txt";

    /// <summary><c>_BODY</c>: <c>b"Hello world!!."</c>, 14 bytes.</summary>
    public static byte[] Body => "Hello world!!."u8.ToArray();

    /// <summary>
    /// <c>_make_bucket(ctx, prefix, hardened=...)</c>: a bucket (emptied and deleted at cleanup), tagged
    /// with <paramref name="tags"/> when given, then, when <paramref name="hardened"/>, versioned,
    /// SSE-S3 (<paramref name="sse"/>) by default and with every public access block on.
    /// </summary>
    public static Task<string> Bucket(
        FidelityContext ctx,
        string prefix,
        bool hardened = true,
        IReadOnlyList<(string Key, string Value)>? tags = null,
        string sse = "AES256") =>
        hardened
            ? S3Fidelity.ScenarioBucket(ctx, prefix, tags, versioned: true, sseAlgorithm: sse, blockPublicAccess: true)
            : S3Fidelity.ScenarioBucket(ctx, prefix, tags, versioned: false);

    /// <summary><c>_list_all(s3, bucket, **kwargs)</c>: every ListObjectsV2 <c>Contents</c> entry, every page.</summary>
    public static async Task<List<S3Object>> ListAll(IAmazonS3 s3, string bucket, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var listed = new List<S3Object>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, ContinuationToken = token });
            listed.AddRange(page.S3Objects ?? []);
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
        return listed;
    }

    /// <summary><c>(o["Key"], o["Size"], o["ETag"])</c> of each listed object.</summary>
    public static List<(string Key, long Size, string ETag)> Triples(IEnumerable<S3Object> listed) =>
        [.. listed.Select(o => (o.Key, o.Size ?? 0, o.ETag))];

    /// <summary><c>put_object(Bucket=bucket, Key=key, Body=body)</c>.</summary>
    public static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, byte[] body, Action<PutObjectRequest>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) };
        configure?.Invoke(request);
        return s3.PutObjectAsync(request);
    }
}
