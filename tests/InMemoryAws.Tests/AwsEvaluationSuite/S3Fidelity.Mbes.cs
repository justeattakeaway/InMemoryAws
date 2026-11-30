using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>s3.mbes-*</c> family's helpers: a "service bucket" (SSE-S3, public access blocked,
/// versioned) seeded with <c>sample content</c> files, its history read back as
/// <c>_entries</c> reads it, and the purge-by-version-id loop.
/// </summary>
public static class S3MbesEstate
{
    /// <summary><c>_FILE1</c>.</summary>
    public static byte[] File1 => "sample content 1"u8.ToArray();

    /// <summary><c>_FILE2</c>.</summary>
    public static byte[] File2 => "sample content 2"u8.ToArray();

    /// <summary><c>_FILE3</c>.</summary>
    public static byte[] File3 => "sample content 3"u8.ToArray();

    /// <summary>The exact message real AWS returns for a schema-invalid body.</summary>
    public const string MalformedXmlMessage =
        "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>S3's <c>NoSuchBucket</c> message.</summary>
    public const string NoSuchBucketMessage = "The specified bucket does not exist";

    /// <summary>S3's <c>NoSuchKey</c> message.</summary>
    public const string NoSuchKeyMessage = "The specified key does not exist.";

    /// <summary>S3's <c>NoSuchVersion</c> message.</summary>
    public const string NoSuchVersionMessage = "The specified version does not exist.";

    /// <summary>
    /// <c>_bucket(ctx, label, versioned=...)</c>: <c>sim2real-mbes-{label}-service-</c> plus a unique
    /// suffix, purged and deleted at cleanup (registered straight after the create), then
    /// PutPublicAccessBlock with all four flags, PutBucketEncryption SSE-S3 and, unless
    /// <paramref name="versioned"/> is false, PutBucketVersioning Enabled.
    /// </summary>
    public static async Task<string> Bucket(FidelityContext ctx, string label, bool versioned = true)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, $"sim2real-mbes-{label}-service-");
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
        if (versioned)
        {
            await S3Fidelity.PutVersioning(s3, name, "Enabled");
        }

        return name;
    }

    /// <summary><c>bucket.split("-service-", 1)[0]</c>: the prefix the seed keys are named after.</summary>
    public static string Service(string bucket) => bucket.Split("-service-", 2)[0];

    /// <summary><c>s3.put_object(Bucket=bucket, Key=key, Body=body)["VersionId"]</c>.</summary>
    public static async Task<string> Put(IAmazonS3 s3, string bucket, string key, byte[] body)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) })).VersionId;
    }

    /// <summary>
    /// <c>_entries(ctx, bucket)</c>: every version then every delete marker of each page, as (kind, key,
    /// version id, is latest), each list in the order S3 returned it.
    /// </summary>
    public static async Task<List<(string Kind, string Key, string VersionId, bool IsLatest)>> Entries(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var entries = new List<(string, string, string, bool)>();
        var request = new ListVersionsRequest { BucketName = bucket };
        while (true)
        {
            var page = await s3.ListVersionsAsync(request);
            var all = page.Versions ?? [];
            entries.AddRange(all.Where(v => v.IsDeleteMarker != true).Select(v => ("version", v.Key, v.VersionId, v.IsLatest == true)));
            entries.AddRange(all.Where(v => v.IsDeleteMarker == true).Select(v => ("marker", v.Key, v.VersionId, v.IsLatest == true)));
            if (page.IsTruncated != true)
            {
                return entries;
            }

            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }
    }

    /// <summary>An entry list as Python's <c>repr</c> shows it.</summary>
    public static string Repr(IEnumerable<(string Kind, string Key, string VersionId, bool IsLatest)> entries) =>
        Py.Repr(entries.ToList());

    /// <summary>
    /// <c>_purge(ctx, bucket)</c>: deletes every version and delete marker, page by page, 1000 per
    /// Quiet DeleteObjects call; returns how many there were.
    /// </summary>
    public static async Task<int> Purge(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var n = 0;
        var request = new ListVersionsRequest { BucketName = bucket };
        while (true)
        {
            var page = await s3.ListVersionsAsync(request);
            var all = page.Versions ?? [];
            var objects = all.Where(v => v.IsDeleteMarker != true).Concat(all.Where(v => v.IsDeleteMarker == true))
                .Select(v => new KeyVersion { Key = v.Key, VersionId = v.VersionId })
                .ToList();
            foreach (var chunk in objects.Chunk(1000))
            {
                await S3Fidelity.DeleteKeys(s3, bucket, chunk, quiet: true);
            }

            n += objects.Count;
            if (page.IsTruncated != true)
            {
                return n;
            }

            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }
    }

    /// <summary><c>_error(fn)</c>: (code, HTTP status, message) of a call that must fail.</summary>
    public static Task<(string? Code, int Status, string? Message)> Error(Func<Task> call) =>
        S3Fidelity.BotoError(call, "expected the call to be rejected, but it succeeded");
}
