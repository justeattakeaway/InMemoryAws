using System.Text;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>s3-csv-*</c> family's estate: a versioned bucket whose default encryption is SSE-KMS with
/// the AWS managed key (<c>_estate_bucket</c>), seeded with one small CSV (<c>_seed</c>).
/// </summary>
public static class S3CsvEstate
{
    /// <summary><c>_KEY</c>: the seeded object's key.</summary>
    public const string Key = "sample.csv";

    /// <summary><c>_CSV</c>: the seeded object, no trailing newline, 58 bytes, a header and three rows.</summary>
    public static byte[] Csv => Encoding.UTF8.GetBytes("Name,Age,City\nJohn,25,New York\nJane,30,London\nBob,35,Paris");

    /// <summary><c>_CSV + b"\nAmy,40,Rome"</c>: the overwrite several checks write over the seed.</summary>
    public static byte[] CsvWithAmy => [.. Csv, .. "\nAmy,40,Rome"u8];

    /// <summary>The bucket tag most of the family's checks write: <c>{"Key": "sim2real", "Value": CHECK}</c>.</summary>
    public static (string Key, string Value)[] CheckTag(string check) => [("sim2real", check)];

    /// <summary>
    /// <c>_estate_bucket(ctx, s3, prefix, kms=..., versioned=...)</c>: a bucket tagged with
    /// <paramref name="tags"/> (none when null), versioned unless <paramref name="versioned"/> is false,
    /// with a key-less <c>aws:kms</c> default unless <paramref name="kms"/> is false (then S3's own
    /// SSE-S3 default); public access is blocked by S3's default. Emptied and deleted at cleanup.
    /// </summary>
    public static Task<string> Bucket(
        FidelityContext ctx,
        string prefix,
        bool kms = true,
        bool versioned = true,
        IReadOnlyList<(string Key, string Value)>? tags = null) =>
        S3Fidelity.ScenarioBucket(ctx, prefix, tags, versioned, kms ? "aws:kms" : null);

    /// <summary>
    /// <c>_seed(s3, bucket, key=None, body=None, **kwargs)</c>: PutObject of the CSV (or
    /// <paramref name="body"/>) as <c>text/csv</c>; <paramref name="configure"/> sets the extra arguments.
    /// </summary>
    public static Task<PutObjectResponse> Seed(
        IAmazonS3 s3,
        string bucket,
        string? key = null,
        byte[]? body = null,
        Action<PutObjectRequest>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new PutObjectRequest
        {
            BucketName = bucket,
            Key = key ?? Key,
            InputStream = new MemoryStream(body ?? Csv),
            ContentType = "text/csv",
        };
        configure?.Invoke(request);
        return s3.PutObjectAsync(request);
    }

    /// <summary><c>_read(resp)</c>: (HTTP status, body bytes) of a GetObject response.</summary>
    public static async Task<(int Status, byte[] Body)> Read(Task<GetObjectResponse> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var response = await call;
        return ((int)response.HttpStatusCode, await S3Fidelity.ReadBody(response));
    }

    /// <summary><c>_read(resp)</c> of the checks that also read the version: (HTTP status, VersionId, body bytes).</summary>
    public static async Task<(int Status, string? VersionId, byte[] Body)> ReadVersion(Task<GetObjectResponse> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var response = await call;
        return ((int)response.HttpStatusCode, response.VersionId, await S3Fidelity.ReadBody(response));
    }
}
