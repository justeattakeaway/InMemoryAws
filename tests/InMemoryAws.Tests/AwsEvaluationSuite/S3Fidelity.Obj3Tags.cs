using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the object tag-limit and object checksum ports of batch s3-obj-3 share: inline tag sets sent
/// as <c>x-amz-tagging</c>, tag sets as boto3 hands them back, HeadObject's status, and every
/// checksum member of an object read (MD5, SHA512 and the xxHash family included).
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>s3.put_object(Bucket=bucket, Key=key, Body=body, Tagging=urlencode(tags))</c>: the SDK writes
    /// <see cref="PutObjectRequest.TagSet"/> as the <c>x-amz-tagging</c> header, each name and value
    /// percent-encoded as UTF-8, in order, as <c>urlencode</c> writes it.
    /// </summary>
    public static Task<PutObjectResponse> PutWithInlineTags(IAmazonS3 s3, string bucket, string key, byte[] body, params (string Key, string Value)[] tags)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })],
        });
    }

    /// <summary><c>s3.get_object_tagging(Bucket=bucket, Key=key[, VersionId=versionId])["TagSet"]</c>.</summary>
    public static async Task<List<Tag>> ReadObjectTagSet(IAmazonS3 s3, string bucket, string key, string? versionId = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var response = await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key, VersionId = versionId });
        return response.Tagging ?? [];
    }

    /// <summary><c>{t["Key"]: t["Value"] for t in tag_set}</c>.</summary>
    public static Dictionary<string, object?> TagSetAsMap(IEnumerable<Tag>? tags) =>
        (tags ?? []).ToDictionary(t => t.Key, t => (object?)t.Value, StringComparer.Ordinal);

    /// <summary>A tag set as boto3's list of <c>{"Key": ..., "Value": ...}</c> dicts.</summary>
    public static List<Dictionary<string, object?>> TagSetAsDicts(IEnumerable<Tag>? tags) =>
        [.. (tags ?? []).Select(t => new Dictionary<string, object?>(StringComparer.Ordinal) { ["Key"] = t.Key, ["Value"] = t.Value })];

    /// <summary>
    /// <c>_head_status(s3, bucket, key)</c>: HeadObject's HTTP status, 200 when the object exists and
    /// the error's status otherwise.
    /// </summary>
    public static async Task<int> HeadObjectHttpStatus(IAmazonS3 s3, string bucket, string key)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var (response, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is not null ? (int)error.StatusCode : (int)response!.HttpStatusCode;
    }

    /// <summary>
    /// The <c>Checksum*</c> members of a GetObject answer as boto3's dict holds them (absent ones
    /// left out), every algorithm included, and <c>ChecksumType</c>.
    /// </summary>
    public static Dictionary<string, object?> AllChecksumMembers(GetObjectResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return ChecksumMemberDict(
            response.ChecksumCRC32, response.ChecksumCRC32C, response.ChecksumCRC64NVME, response.ChecksumSHA1, response.ChecksumSHA256,
            response.ChecksumMD5, response.ChecksumSHA512, response.ChecksumXXHASH64, response.ChecksumXXHASH3, response.ChecksumXXHASH128,
            response.ChecksumType?.Value);
    }

    /// <summary><see cref="AllChecksumMembers(GetObjectResponse)"/> of a HeadObject answer.</summary>
    public static Dictionary<string, object?> AllChecksumMembers(GetObjectMetadataResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return ChecksumMemberDict(
            response.ChecksumCRC32, response.ChecksumCRC32C, response.ChecksumCRC64NVME, response.ChecksumSHA1, response.ChecksumSHA256,
            response.ChecksumMD5, response.ChecksumSHA512, response.ChecksumXXHASH64, response.ChecksumXXHASH3, response.ChecksumXXHASH128,
            response.ChecksumType?.Value);
    }

    /// <summary><c>attrs.get("Checksum", {})</c> of GetObjectAttributes, every algorithm included.</summary>
    public static Dictionary<string, object?> AllChecksumMembers(Checksum? checksum) =>
        checksum is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : ChecksumMemberDict(
                checksum.ChecksumCRC32, checksum.ChecksumCRC32C, checksum.ChecksumCRC64NVME, checksum.ChecksumSHA1, checksum.ChecksumSHA256,
                checksum.ChecksumMD5, checksum.ChecksumSHA512, checksum.ChecksumXXHASH64, checksum.ChecksumXXHASH3, checksum.ChecksumXXHASH128,
                checksum.ChecksumType?.Value);

    /// <summary>A ListObjectsV2 entry's <c>(Key, ChecksumAlgorithm, ChecksumType)</c> as boto3 lists them.</summary>
    public static (string Key, List<string>? Algorithms, string? Type) ListedChecksum(S3Object entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        List<string>? algorithms = entry.ChecksumAlgorithm is { Count: > 0 } listed ? [.. listed] : null;
        return (entry.Key, algorithms, entry.ChecksumType?.Value);
    }

    /// <summary>Every entry <c>list_objects_v2</c> lists in <paramref name="bucket"/> (every page) under <paramref name="prefix"/>.</summary>
    public static async Task<List<S3Object>> ListObjectEntries(IAmazonS3 s3, string bucket, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var entries = new List<S3Object>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, ContinuationToken = token });
            entries.AddRange(page.S3Objects ?? []);
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
        return entries;
    }

    private static Dictionary<string, object?> ChecksumMemberDict(
        string? crc32, string? crc32c, string? crc64nvme, string? sha1, string? sha256,
        string? md5, string? sha512, string? xxhash64, string? xxhash3, string? xxhash128, string? type)
    {
        var members = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in new[]
        {
            ("ChecksumCRC32", crc32), ("ChecksumCRC32C", crc32c), ("ChecksumCRC64NVME", crc64nvme), ("ChecksumSHA1", sha1),
            ("ChecksumSHA256", sha256), ("ChecksumMD5", md5), ("ChecksumSHA512", sha512), ("ChecksumXXHASH64", xxhash64),
            ("ChecksumXXHASH3", xxhash3), ("ChecksumXXHASH128", xxhash128), ("ChecksumType", type),
        })
        {
            if (!string.IsNullOrEmpty(value))
            {
                members[name] = value;
            }
        }

        return members;
    }
}
