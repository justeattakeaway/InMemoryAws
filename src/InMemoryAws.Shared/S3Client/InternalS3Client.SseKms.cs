using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace InMemoryAws.S3;

internal sealed partial class InternalS3Client
{
    /// <summary>Headers a successful answer carries that its operation's output models no member for.</summary>
    internal Dictionary<string, string> ResponseHeaders { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Refuses an SSE-KMS encryption context (<c>x-amz-server-side-encryption-context</c>) that is not
    /// base64 of a UTF-8 JSON object whose every value is a string.
    /// </summary>
    private static void CheckEncryptionContext(string? context)
    {
        if (context is null)
        {
            return;
        }

        var valid = false;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(context));
            valid = document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.EnumerateObject().All(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.String);
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException)
        {
        }

        if (!valid)
        {
            throw S3Errors.InvalidArgument(
                "The header 'x-amz-server-side-encryption-context' shall be Base64-encoded UTF-8 string holding JSON which represents a string-string map",
                "x-amz-server-side-encryption-context",
                context);
        }
    }

    /// <summary>
    /// A single-part object's ETag: the MD5 of its bytes, except under SSE-KMS, where S3's ETag is not
    /// the MD5 (and differs between two writes of the same bytes): 32 random hex digits, quoted.
    /// </summary>
    private static string SinglePartETag(byte[] data, string serverSideEncryption)
    {
        if (serverSideEncryption is not ("aws:kms" or "aws:kms:dsse"))
        {
            return S3Checksums.ETag(data);
        }

        var digest = new byte[16];
        using (var random = RandomNumberGenerator.Create())
        {
            random.GetBytes(digest);
        }

        return "\"" + string.Concat(digest.Select(b => b.ToString("x2", CultureInfo.InvariantCulture))) + "\"";
    }

    /// <summary>
    /// The KMS key an SSE-KMS write reports: the one the request or the bucket's default named (a bare
    /// key id as the key ARN in the bucket's region, as S3 reports it), else the account's AWS managed
    /// key for S3 (<c>aws/s3</c>) in the bucket's region, by its key ARN. Null for any other encryption.
    /// </summary>
    private string? SseKmsKeyArn(S3Bucket bucket, string serverSideEncryption, string? named)
    {
        if (named is not null && Guid.TryParseExact(named, "D", out _))
        {
            return $"arn:aws:kms:{bucket.Region}:{_cloud.CurrentAccountId}:key/{named}";
        }

        if (named is not null || serverSideEncryption is not ("aws:kms" or "aws:kms:dsse"))
        {
            return named;
        }

        // The managed key's id is stable per account and region, as AWS's is.
        var hash = S3Checksums.Md5(Encoding.UTF8.GetBytes($"aws/s3:{_cloud.CurrentAccountId}:{bucket.Region}"));
        return $"arn:aws:kms:{bucket.Region}:{_cloud.CurrentAccountId}:key/{new Guid(hash):D}";
    }
}
