using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the restore request checks share: an archived object, the RestoreObject body boto3 sends,
/// that body sent raw with a checksum header of the check's choosing (botocore's <c>before-sign</c>
/// hooks rewrite the header the SDK computed, which the .NET SDK can't), and the restore marker.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// The body boto3 serializes for <c>RestoreRequest={"Days": days, "GlacierJobParameters": {"Tier": tier}}</c>,
    /// leaving out what is null.
    /// </summary>
    public static byte[] RestoreRequestXml(int? days, string? jobTier)
    {
        var xml = "<RestoreRequest xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
            + (days is { } d ? $"<Days>{d.ToString(System.Globalization.CultureInfo.InvariantCulture)}</Days>" : string.Empty)
            + (jobTier is null ? string.Empty : $"<GlacierJobParameters><Tier>{jobTier}</Tier></GlacierJobParameters>")
            + "</RestoreRequest>";
        return System.Text.Encoding.UTF8.GetBytes(xml);
    }

    /// <summary>
    /// <c>s3.restore_object(Bucket=..., Key=..., ChecksumAlgorithm=algorithm, RestoreRequest=...)</c> with a
    /// hook that sets <c>x-amz-checksum-&lt;algorithm&gt;</c> to <paramref name="checksumOf"/> of the body:
    /// the request goes out raw, SigV4-signed, as botocore sends it. Returns the status and, for a
    /// refusal, S3's code and message.
    /// </summary>
    public static Task<(int Status, string? Code, string? Message)> RestoreWithChecksum(
        FidelityContext ctx, string bucket, string key, byte[] body, string algorithm, Func<byte[], string> checksumOf)
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        ArgumentNullException.ThrowIfNull(checksumOf);
        var headers = new Dictionary<string, string>
        {
            ["content-type"] = "application/xml",
            ["x-amz-sdk-checksum-algorithm"] = algorithm,
            ["x-amz-checksum-" + algorithm.ToLowerInvariant()] = checksumOf(body),
        };
        return SignedRaw(ctx, "POST", bucket, key, [("restore", string.Empty)], headers, body);
    }

    /// <summary>
    /// <c>s3.restore_object(Bucket=..., Key=..., RestoreRequest=...)</c> sent raw, SigV4-signed, with
    /// <paramref name="body"/> as boto3 writes it: the .NET SDK rewrites some tiers' spelling
    /// (<c>bulk</c> goes out as <c>Bulk</c>). Returns the status and, for a refusal, S3's code and message.
    /// </summary>
    public static Task<(int Status, string? Code, string? Message)> RestoreRaw(FidelityContext ctx, string bucket, string key, byte[] body) =>
        SignedRaw(ctx, "POST", bucket, key, [("restore", string.Empty)], new Dictionary<string, string> { ["content-type"] = "application/xml" }, body);

    /// <summary>
    /// <c>s3.restore_object(Bucket=..., Key=..., RestoreRequest={"Days": days, "GlacierJobParameters": {"Tier": jobTier}}, [ChecksumAlgorithm=...])</c>:
    /// the response's HTTP status. The .NET SDK writes <c>Tier</c> under GlacierJobParameters
    /// (its <c>RetrievalTier</c> is the request's top-level Tier).
    /// </summary>
    public static async Task<int> RestoreStatus(
        IAmazonS3 s3, string bucket, string key, int? days, string? jobTier = null, string? checksumAlgorithm = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new RestoreObjectRequest { BucketName = bucket, Key = key, Days = days };
        if (jobTier is not null)
        {
            request.Tier = new GlacierJobTier(jobTier);
        }

        if (checksumAlgorithm is not null)
        {
            request.ChecksumAlgorithm = new ChecksumAlgorithm(checksumAlgorithm);
        }

        return (int)(await s3.RestoreObjectAsync(request)).HttpStatusCode;
    }

    /// <summary><c>s3.put_object(Bucket=..., Key=..., Body=body, StorageClass=storageClass)</c>.</summary>
    public static Task<PutObjectResponse> PutArchived(IAmazonS3 s3, string bucket, string key, byte[] body, string storageClass = "GLACIER")
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            StorageClass = new S3StorageClass(storageClass),
        });
    }

    /// <summary><c>email.utils.parsedate_to_datetime(re.search(r'expiry-date="([^"]+)"', header))</c>; null without one.</summary>
    public static DateTimeOffset? RestoreExpiry(string? header)
    {
        var found = System.Text.RegularExpressions.Regex.Match(header ?? string.Empty, "expiry-date=\"([^\"]+)\"");
        return found.Success
            ? DateTimeOffset.Parse(found.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal).ToUniversalTime()
            : null;
    }

    /// <summary><c>_next_midnight(at)</c>: the first 00:00 UTC strictly after <paramref name="at"/>.</summary>
    public static DateTimeOffset NextUtcMidnight(DateTimeOffset at) => new(at.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
}
