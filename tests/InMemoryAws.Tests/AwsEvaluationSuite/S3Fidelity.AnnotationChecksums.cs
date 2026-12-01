using System.IO.Hashing;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the annotation checksum and validation ports share: each algorithm's digest as the checks
/// compute it, a full GetObjectAnnotation read, its checksum members as boto3's dict, and the
/// checks' small listing and refusal helpers.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// The base64 checksum S3 expects in <c>x-amz-checksum-&lt;algorithm&gt;</c> for <paramref name="data"/>:
    /// the checks' <c>zlib.crc32</c>, <c>checksums.crc64nvme</c>, <c>hashlib</c> and awscrt's
    /// <c>XXHash</c> digests, each big-endian.
    /// </summary>
    public static string AnnotationChecksum(string algorithm, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        ArgumentNullException.ThrowIfNull(data);
        return algorithm switch
        {
            "CRC32" => Crc32B64(data),
            "CRC32C" => Crc32CB64(data),
            "CRC64NVME" => Crc64NvmeB64(data),
#pragma warning disable CA5350, CA5351 // The checks' digests, not security.
            "SHA1" => Convert.ToBase64String(SHA1.HashData(data)),
            "MD5" => Convert.ToBase64String(MD5.HashData(data)),
#pragma warning restore CA5350, CA5351
            "SHA256" => Convert.ToBase64String(SHA256.HashData(data)),
            "SHA512" => Convert.ToBase64String(SHA512.HashData(data)),
            "XXHASH64" => Convert.ToBase64String(XxHash64.Hash(data)),
            "XXHASH3" => Convert.ToBase64String(XxHash3.Hash(data)),
            "XXHASH128" => Convert.ToBase64String(XxHash128.Hash(data)),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown checksum algorithm."),
        };
    }

    /// <summary>
    /// <c>s3.get_object_annotation(Bucket=..., Key=..., AnnotationName=..., [ChecksumMode="ENABLED"], [VersionId=...])</c>:
    /// the payload read whole, and the response for its other members.
    /// </summary>
    public static async Task<(byte[] Payload, GetObjectAnnotationResponse Response)> ReadAnnotation(
        IAmazonS3 s3, string bucket, string key, string name, bool checksumMode = false, string? versionId = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new GetObjectAnnotationRequest { BucketName = bucket, Key = key, AnnotationName = name, VersionId = versionId };
        if (checksumMode)
        {
            request.ChecksumMode = ChecksumMode.ENABLED;
        }

        using var response = await s3.GetObjectAnnotationAsync(request);
        using var memory = new MemoryStream();
        await response.ResponseStream.CopyToAsync(memory);
        return (memory.ToArray(), response);
    }

    /// <summary>
    /// <c>{k: v for k, v in response.items() if k.startswith("Checksum") and k != "ChecksumType"}</c>
    /// of a GetObjectAnnotation answer: its algorithm-specific checksum members.
    /// </summary>
    public static Dictionary<string, object?> AnnotationChecksumMembers(GetObjectAnnotationResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var members = new Dictionary<string, object?>(StringComparer.Ordinal);
        void Add(string name, string? value)
        {
            if (value is not null)
            {
                members[name] = value;
            }
        }

        Add("ChecksumCRC32", response.ChecksumCRC32);
        Add("ChecksumCRC32C", response.ChecksumCRC32C);
        Add("ChecksumCRC64NVME", response.ChecksumCRC64NVME);
        Add("ChecksumSHA1", response.ChecksumSHA1);
        Add("ChecksumSHA256", response.ChecksumSHA256);
        Add("ChecksumSHA512", response.ChecksumSHA512);
        Add("ChecksumMD5", response.ChecksumMD5);
        Add("ChecksumXXHASH64", response.ChecksumXXHASH64);
        Add("ChecksumXXHASH3", response.ChecksumXXHASH3);
        Add("ChecksumXXHASH128", response.ChecksumXXHASH128);
        return members;
    }

    /// <summary><c>response.get(f"Checksum{algorithm}")</c> of a GetObjectAnnotation answer.</summary>
    public static string? AnnotationChecksumMember(GetObjectAnnotationResponse response, string algorithm)
    {
        ArgumentNullException.ThrowIfNull(response);
        return AnnotationChecksumMembers(response).GetValueOrDefault("Checksum" + algorithm) as string;
    }

    /// <summary><c>put.get(f"Checksum{algorithm}")</c> of a PutObjectAnnotation answer.</summary>
    public static string? AnnotationChecksumMember(PutObjectAnnotationResponse response, string algorithm)
    {
        ArgumentNullException.ThrowIfNull(response);
        return algorithm switch
        {
            "CRC32" => response.ChecksumCRC32,
            "CRC32C" => response.ChecksumCRC32C,
            "CRC64NVME" => response.ChecksumCRC64NVME,
            "SHA1" => response.ChecksumSHA1,
            "SHA256" => response.ChecksumSHA256,
            "SHA512" => response.ChecksumSHA512,
            "MD5" => response.ChecksumMD5,
            "XXHASH64" => response.ChecksumXXHASH64,
            "XXHASH3" => response.ChecksumXXHASH3,
            "XXHASH128" => response.ChecksumXXHASH128,
            _ => null,
        };
    }

    /// <summary>
    /// A PutObjectAnnotation request whose <c>Checksum{algorithm}</c> member is <paramref name="value"/>:
    /// the checks' <c>**{f"Checksum{algorithm}": value}</c>.
    /// </summary>
    public static void SetAnnotationChecksum(PutObjectAnnotationRequest request, string algorithm, string value)
    {
        ArgumentNullException.ThrowIfNull(request);
        switch (algorithm)
        {
            case "CRC32": request.ChecksumCRC32 = value; break;
            case "CRC32C": request.ChecksumCRC32C = value; break;
            case "CRC64NVME": request.ChecksumCRC64NVME = value; break;
            case "SHA1": request.ChecksumSHA1 = value; break;
            case "SHA256": request.ChecksumSHA256 = value; break;
            case "SHA512": request.ChecksumSHA512 = value; break;
            case "MD5": request.ChecksumMD5 = value; break;
            case "XXHASH64": request.ChecksumXXHASH64 = value; break;
            case "XXHASH3": request.ChecksumXXHASH3 = value; break;
            case "XXHASH128": request.ChecksumXXHASH128 = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown checksum algorithm.");
        }
    }

    /// <summary>
    /// <c>s3.put_object_annotation(Bucket=..., Key=..., AnnotationName=..., AnnotationPayload=..., ...)</c>
    /// with the optional members the checks pass.
    /// </summary>
    public static Task<PutObjectAnnotationResponse> PutAnnotation(
        IAmazonS3 s3, string bucket, string key, string name, byte[] payload,
        string? checksumAlgorithm = null, string? versionId = null, string? objectIfMatch = null,
        Action<PutObjectAnnotationRequest>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new PutObjectAnnotationRequest
        {
            BucketName = bucket,
            Key = key,
            AnnotationName = name,
            AnnotationPayload = new MemoryStream(payload),
            VersionId = versionId,
            ObjectIfMatch = objectIfMatch,
        };
        if (checksumAlgorithm is not null)
        {
            request.ChecksumAlgorithm = new ChecksumAlgorithm(checksumAlgorithm);
        }

        configure?.Invoke(request);
        return s3.PutObjectAnnotationAsync(request);
    }

    /// <summary>
    /// <c>sorted(a["AnnotationName"] for a in s3.list_object_annotations(Bucket=..., Key=...)["Annotations"])</c>.
    /// </summary>
    public static async Task<List<string>> SortedAnnotationNames(IAmazonS3 s3, string bucket, string key, string? versionId = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var listed = await s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = key, VersionId = versionId });
        return [.. AnnotationNames(listed).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Every annotation name on the object across all pages of ListObjectAnnotations, sorted: the
    /// checks' paginated <c>list_object_annotations</c>.
    /// </summary>
    public static async Task<List<string>> AllAnnotationNames(IAmazonS3 s3, string bucket, string key)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var names = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = key, ContinuationToken = token });
            names.AddRange(AnnotationNames(page));
            token = page.NextContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary><c>s3.put_bucket_tagging(Bucket=..., Tagging={"TagSet": [{"Key": "sim2real", "Value": CHECK}]})</c>.</summary>
    public static Task TagBucket(IAmazonS3 s3, string bucket, string check)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [new Tag { Key = "sim2real", Value = check }],
        });
    }

    /// <summary>
    /// The checks' <c>_refusal(fn)</c> with the status: <c>(code, message, HTTP status)</c> of the error
    /// <paramref name="call"/> raises; an unexpected success fails the check.
    /// </summary>
    public static async Task<(string? Code, string? Message, int Status)> RefusalWithStatus(Func<Task> call, string? whenSucceeded = null)
    {
        var error = await Error(call, whenSucceeded ?? "the call was expected to be refused but succeeded");
        return (error.Code, error.Message, (int)error.StatusCode);
    }

    /// <summary>
    /// A SigV4-signed raw request (path style, on the region's endpoint) for what the .NET SDK refuses
    /// to send or rewrites where boto3 sends it as given: an empty required member, a value outside an
    /// enum's spelling. Returns the status and, for a refusal, S3's code and message.
    /// </summary>
    public static async Task<(int Status, string? Code, string? Message)> SignedRaw(
        FidelityContext ctx,
        string method,
        string bucket,
        string? key,
        IReadOnlyList<(string Name, string Value)> query,
        IReadOnlyDictionary<string, string>? headers = null,
        byte[]? body = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(query);
        var host = $"s3.{ctx.Region}.amazonaws.com";
        var path = key is null ? $"/{bucket}" : $"/{bucket}/{key}";
        var canonicalQuery = string.Join("&", query
            .Select(q => (Name: Uri.EscapeDataString(q.Name), Value: Uri.EscapeDataString(q.Value)))
            .OrderBy(q => q.Name, StringComparer.Ordinal)
            .Select(q => $"{q.Name}={q.Value}"));
        var payload = body ?? [];
        var signed = SignHeaders(ctx.Region, method, host, path, payload, FidelityTime.UtcNow.UtcDateTime, headers, canonicalQuery);
        var url = $"https://{host}{Quote(path, "/~")}" + (canonicalQuery.Length > 0 ? "?" + canonicalQuery : string.Empty);
        var (status, _, response) = await Send(ctx, method, url, signed, body);
        if (status < 300 || response.Length == 0)
        {
            return (status, null, null);
        }

        var (code, message) = XmlCodeMessage(response);
        return (status, code, message);
    }

    /// <summary>Python's <c>repr</c> of a <c>(code, message)</c> or <c>(code, message, status)</c> tuple.</summary>
    public static string Repr((string? Code, string? Message, int Status) refusal) =>
        $"({Py.Repr(refusal.Code)}, {Py.Repr(refusal.Message)}, {refusal.Status})";
}
