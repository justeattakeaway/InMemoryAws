using System.Text;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>sigv4-header-values</c> checks' <c>_signed_put</c>: a PutObject SigV4-signed by hand, so a
/// check can choose how a header value is canonicalized and how the canonical request is hashed.
/// </summary>
public static class S3SignedHeaderValues
{
    /// <summary>
    /// <c>_signed_put(ctx, s3, bucket, key, body, extra, ...)</c>: PUTs <paramref name="body"/> with
    /// <paramref name="extra"/> headers, path style, signed at the server's clock. Each canonical header
    /// value is <paramref name="canonicalValue"/> of the value sent, and the canonical request is hashed
    /// as <paramref name="canonicalEncoding"/> bytes. Header values go on the wire as given (a value's
    /// characters are its ISO-8859-1 bytes). Returns (status, body).
    /// </summary>
    public static async Task<(int Status, byte[] Body)> SignedPut(
        FidelityContext ctx,
        string bucket,
        string key,
        byte[] body,
        IReadOnlyDictionary<string, string> extra,
        Func<string, string> canonicalValue,
        Encoding canonicalEncoding)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(extra);
        ArgumentNullException.ThrowIfNull(canonicalValue);
        ArgumentNullException.ThrowIfNull(canonicalEncoding);
        var (url, host, _) = S3Fidelity.PathStyleTarget(ctx.Region, bucket, key);
        var now = await S3Fidelity.ServerNow(ctx, ctx.Region, bucket);
        var amzDate = S3Fidelity.AmzDate(now);
        var day = amzDate[..8];
        var path = S3Fidelity.Quote($"/{bucket}/{key}", "/~");
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = host,
            ["x-amz-date"] = amzDate,
            ["x-amz-content-sha256"] = S3Fidelity.Sha256Hex(body),
        };
        foreach (var (name, value) in extra)
        {
            headers[name.ToLowerInvariant()] = value;
        }

        var names = headers.Keys.Order(StringComparer.Ordinal).ToList();
        var canonicalRequest = string.Join(
            "\n",
            "PUT",
            path,
            string.Empty,
            string.Concat(names.Select(n => $"{n}:{canonicalValue(headers[n])}\n")),
            string.Join(";", names),
            headers["x-amz-content-sha256"]);
        var scope = $"{day}/{ctx.Region}/s3/aws4_request";
        var toSign = string.Join("\n", "AWS4-HMAC-SHA256", amzDate, scope, S3Fidelity.Sha256Hex(canonicalEncoding.GetBytes(canonicalRequest)));
        var signature = S3Fidelity.HmacHex(S3Fidelity.SigningKey(S3Fidelity.SecretKey, day, ctx.Region), toSign);
        headers["authorization"] = $"AWS4-HMAC-SHA256 Credential={S3Fidelity.AccessKey}/{scope}, SignedHeaders={string.Join(";", names)}, Signature={signature}";
        headers["content-length"] = body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (status, _, answer) = await S3Fidelity.Send(ctx, "PUT", url, headers, body);
        return (status, answer);
    }

    /// <summary><c>value.strip()</c>.</summary>
    public static string Trimmed(string value) => (value ?? string.Empty).Trim();

    /// <summary><c>" ".join(value.split())</c>: trimmed, each inner whitespace run (TAB included) folded to one space.</summary>
    public static string Folded(string value) =>
        string.Join(" ", (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary><c>_error_xml(body)</c>: the (Code, Message) of an S3 XML error body.</summary>
    public static (string? Code, string? Message) ErrorXml(byte[] body)
    {
        var fields = S3Fidelity.XmlFields(body);
        return (fields?.GetValueOrDefault("Code"), fields?.GetValueOrDefault("Message"));
    }
}
