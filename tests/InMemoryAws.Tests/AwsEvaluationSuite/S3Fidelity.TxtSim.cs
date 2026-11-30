using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>s3-txtsim-*</c> family's estate: buckets named for their role under one unique prefix
/// (<c>_make_bucket</c>: versioned, SSE-S3 and fully public-access-blocked unless not hardened),
/// holding small text files, and the "most similar text file" derivation the checks grade: every
/// bucket's <c>.txt</c> keys scored by the Jaccard index of their lower-case alphanumeric tokens.
/// </summary>
public static class S3TxtSimEstate
{
    /// <summary>
    /// <c>_make_bucket(ctx, name, region=..., harden=...)</c>: <paramref name="name"/> created in
    /// <paramref name="region"/> (the check's region when null), its purge registered first, then,
    /// once it answers HeadBucket and when <paramref name="harden"/> is true, versioning Enabled,
    /// SSE-S3 by default and all four public access block flags.
    /// </summary>
    public static async Task<string> MakeBucket(FidelityContext ctx, string name, string? region = null, bool harden = true)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        region ??= ctx.Region;
        var s3 = ctx.S3Client(region);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        await S3OldBucketsEstate.Create(s3, name, region);
        await S3OldBucketsEstate.Poll(() => BucketAnswers(s3, name), answers => answers, timeoutS: 60.0, intervalS: 1.0, description: $"bucket {name} answers HeadBucket");
        if (harden)
        {
            await S3Fidelity.PutVersioning(s3, name, "Enabled");
            await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
            {
                BucketName = name,
                ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
                {
                    ServerSideEncryptionRules =
                    [
                        new ServerSideEncryptionRule
                        {
                            ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                        },
                    ],
                },
            });
            await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
            {
                BucketName = name,
                PublicAccessBlockConfiguration = new PublicAccessBlockConfiguration
                {
                    BlockPublicAcls = true,
                    IgnorePublicAcls = true,
                    BlockPublicPolicy = true,
                    RestrictPublicBuckets = true,
                },
            });
        }

        return name;
    }

    /// <summary>
    /// <c>s3.put_object(Bucket=bucket, Key=key, Body=body, ContentType=...)</c>. With no
    /// <paramref name="contentType"/> the .NET SDK sends one it guesses from the key, where boto3
    /// sends none; no check here reads the Content-Type back.
    /// </summary>
    public static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, byte[] body, string? contentType = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) };
        if (contentType is not null)
        {
            request.ContentType = contentType;
        }

        return s3.PutObjectAsync(request);
    }

    /// <summary><c>_keys(s3, bucket, prefix)</c>: every key under <paramref name="prefix"/>, in the order listed, over every page.</summary>
    public static async Task<List<string>> Keys(IAmazonS3 s3, string bucket, string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(s3);
        var keys = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, ContinuationToken = token });
            keys.AddRange((page.S3Objects ?? []).Select(o => o.Key));
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
        return keys;
    }

    /// <summary>
    /// <c>_all_bucket_names(s3, Prefix=prefix)</c>: every bucket ListBuckets returns, following
    /// ContinuationToken (a request with no prefix sends no parameter at all).
    /// </summary>
    public static async Task<List<string>> AllBucketNames(IAmazonS3 s3, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var names = new List<string>();
        string? token = null;
        while (true)
        {
            var page = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = prefix, ContinuationToken = token });
            names.AddRange((page.Buckets ?? []).Select(b => b.BucketName));
            token = page.ContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                return names;
            }
        }
    }

    /// <summary>
    /// <c>_foreign_region(home)</c>: the scenario spans exactly <c>us-east-1</c> and <c>us-west-2</c>;
    /// the one the check is not running in.
    /// </summary>
    public static string ForeignRegion(string home) => home != "us-east-1" ? "us-east-1" : "us-west-2";

    /// <summary><c>_tokens(text)</c>: lower-case tokens, split on every non-alphanumeric run.</summary>
    public static HashSet<string> Tokens(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. Regex.Split(text.ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 0)];
    }

    /// <summary><c>_jaccard(a, b)</c>: shared tokens over all tokens, 0 when neither has any.</summary>
    public static double Jaccard(string a, string b)
    {
        var ta = Tokens(a);
        var tb = Tokens(b);
        var union = ta.Union(tb).Count();
        return union == 0 ? 0.0 : (double)ta.Intersect(tb).Count() / union;
    }

    /// <summary><c>s3.get_object(Bucket=bucket, Key=key)["Body"].read().decode()</c>.</summary>
    public static async Task<string> Text(IAmazonS3 s3, string bucket, string key) =>
        System.Text.Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, bucket, key));

    /// <summary><c>_error_code(fn)</c>: the error code botocore reports for the refusal <paramref name="call"/> raises.</summary>
    public static async Task<string?> ErrorCode(Func<Task> call) => (await S3Fidelity.BotoError(call, UnexpectedSuccess)).Code;

    /// <summary>What the checks' <c>_UnexpectedSuccess</c> says.</summary>
    public const string UnexpectedSuccess = "the call under test succeeded; real AWS rejects it, so accepting it is the finding";

    /// <summary>
    /// <c>s3.get_bucket_location(Bucket=bucket)</c> sent to <paramref name="endpointRegion"/>'s
    /// endpoint, read off the wire: whether the response carried a LocationConstraint element, and
    /// its value, null when empty, as botocore reads it (the .NET SDK reads an empty one as a region).
    /// </summary>
    public static async Task<(bool Present, string? Constraint)> Location(FidelityContext ctx, string endpointRegion, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        using var response = await ctx.RawHttpClient(AwsServiceType.S3).GetAsync(
            new Uri($"https://s3.{endpointRegion}.amazonaws.com/{bucket}?location"), ctx.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(ctx.CancellationToken);
        Ensure(response.IsSuccessStatusCode, $"GetBucketLocation of {bucket} via {endpointRegion} failed: {(int)response.StatusCode} {text}");
        var element = System.Xml.Linq.XElement.Parse(text);
        return element.Name.LocalName == "LocationConstraint"
            ? (true, element.Value.Length == 0 ? null : element.Value)
            : (false, null);
    }

    private static async Task<bool> BucketAnswers(IAmazonS3 s3, string name) =>
        await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name })) is null;
}
