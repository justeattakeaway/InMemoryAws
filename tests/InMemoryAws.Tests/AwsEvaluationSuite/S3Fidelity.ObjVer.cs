using System.Text;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>s3-objver-*</c> family's estate: a versioned bucket (<c>_new_versioned_bucket</c>) holding
/// two text objects written one server-second apart (<c>_seed_estate</c>), so "the most recently
/// modified object" is decidable from <c>LastModified</c>.
/// </summary>
public static class S3ObjVerEstate
{
    /// <summary><c>_PROD_KEY</c>: written first, as <c>text/plain</c>.</summary>
    public const string ProdKey = "prod_data.txt";

    /// <summary><c>_ARCHIVE_KEY</c>: written second, with no Content-Type.</summary>
    public const string ArchiveKey = "archive_data.txt";

    /// <summary><c>_PROD_BODY</c>.</summary>
    public static byte[] ProdBody => Encoding.UTF8.GetBytes("Production data for e-commerce system");

    /// <summary><c>_ARCHIVE_BODY</c>.</summary>
    public static byte[] ArchiveBody => Encoding.UTF8.GetBytes("Archived records from 2021 migration");

    /// <summary><c>_CLOCK_DEADLINE_S</c>: the bound on the server-clock barrier.</summary>
    public const double ClockDeadlineSeconds = 30.0;

    /// <summary>
    /// <c>_new_versioned_bucket(ctx, s3, prefix, versioned=...)</c>: a bucket tagged with
    /// <paramref name="tags"/> (none when null), versioning enabled unless <paramref name="versioned"/>
    /// is false, emptied and deleted at cleanup.
    /// </summary>
    public static Task<string> NewVersionedBucket(
        FidelityContext ctx,
        string prefix,
        bool versioned = true,
        IReadOnlyList<(string Key, string Value)>? tags = null) =>
        S3Fidelity.ScenarioBucket(ctx, prefix, tags, versioned);

    /// <summary>
    /// <c>_seed_estate(s3, bucket)</c>: prod_data.txt, then (once the server clock has passed its
    /// LastModified second) archive_data.txt. Returns both PutObject responses.
    /// </summary>
    public static async Task<(PutObjectResponse Prod, PutObjectResponse Archive)> SeedEstate(FidelityContext ctx, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        var prod = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ProdKey, InputStream = new MemoryStream(ProdBody), ContentType = "text/plain" });
        await S3Fidelity.AfterSecond(ctx, bucket, await S3Fidelity.LastModified(s3, bucket, ProdKey, prod.VersionId), ClockDeadlineSeconds);
        var archive = await S3Fidelity.PutWithoutContentType(ctx, bucket, ArchiveKey, ArchiveBody);
        return (prod, archive);
    }

    /// <summary><c>_latest(s3, bucket)</c>: the current version of each live key, the <c>Versions[?IsLatest]</c> selection.</summary>
    public static async Task<List<S3ObjectVersion>> Latest(IAmazonS3 s3, string bucket) =>
        [.. (await S3Fidelity.AllVersions(s3, bucket)).Versions.Where(v => v.IsLatest == true)];

    /// <summary>
    /// <c>_all_versions(s3, bucket, Prefix=prefix)</c>: every version and every delete marker under
    /// <paramref name="prefix"/>, following KeyMarker/VersionIdMarker to the end.
    /// </summary>
    public static async Task<(List<S3ObjectVersion> Versions, List<S3ObjectVersion> Markers)> AllVersions(IAmazonS3 s3, string bucket, string prefix)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var versions = new List<S3ObjectVersion>();
        var markers = new List<S3ObjectVersion>();
        string? keyMarker = null;
        string? versionMarker = null;
        while (true)
        {
            var page = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = prefix, KeyMarker = keyMarker, VersionIdMarker = versionMarker });
            foreach (var version in page.Versions ?? [])
            {
                (version.IsDeleteMarker == true ? markers : versions).Add(version);
            }

            if (page.IsTruncated != true)
            {
                return (versions, markers);
            }

            keyMarker = page.NextKeyMarker;
            versionMarker = page.NextVersionIdMarker;
        }
    }

    /// <summary>
    /// The <c>x-amz-delete-marker</c> and <c>x-amz-version-id</c> headers of a refusal, the <c>hdrs</c>
    /// the family's <c>_error</c> returns. botocore keeps an error response's headers and the .NET SDK
    /// doesn't, so the request is sent again over raw HTTP (<see cref="S3Fidelity.RawObject"/>).
    /// </summary>
    public static Dictionary<string, string> MarkerHeaders(RawS3Answer raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return new[] { "x-amz-delete-marker", "x-amz-version-id" }
            .Where(raw.Headers.ContainsKey)
            .ToDictionary(h => h, h => raw.Headers[h], StringComparer.Ordinal);
    }
}
