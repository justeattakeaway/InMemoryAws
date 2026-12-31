using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using InMemoryAws.S3;

namespace InMemoryAws.Http;

/// <summary>
/// AWS Signature Version 4: the key it signs with and the canonical forms it signs. Which requests are
/// checked, and what a mismatch answers, stays with each service's authentication
/// (<see cref="S3RequestAuthentication"/>, <see cref="AwsCallerResolver"/>).
/// </summary>
internal static class SigV4
{
    /// <summary>The algorithm a SigV4 request names.</summary>
    public const string Algorithm = "AWS4-HMAC-SHA256";

    /// <summary>The whitespace SigV4 folds inside a header value besides the space.</summary>
    private static readonly char[] Tab = ['\t'];

    /// <summary>The key SigV4 signs with: HMACs of the date, region and service, keyed by the secret.</summary>
    public static byte[] SigningKey(string secret, string date, string region, string service)
    {
        var key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), date);
        key = Hmac(key, region);
        key = Hmac(key, service);
        return Hmac(key, "aws4_request");
    }

    /// <summary>HMAC-SHA256 of <paramref name="text"/>'s UTF-8 bytes.</summary>
    public static byte[] Hmac(byte[] key, string text)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>
    /// The query in SigV4's canonical form: every parameter (but a presigned URL's signature) encoded,
    /// sorted by name and then value, a parameter without a value given an empty one.
    /// </summary>
    public static string CanonicalQuery(string rawQuery, bool presigned)
    {
        var pairs = new List<(string Name, string Value)>();
        foreach (var part in rawQuery.Split('&'))
        {
            if (part.Length == 0)
            {
                continue;
            }

            var eq = part.IndexOf('=', StringComparison.Ordinal);
            var name = S3Addressing.PercentDecode(eq < 0 ? part : part.Substring(0, eq));
            var value = eq < 0 ? string.Empty : S3Addressing.PercentDecode(part.Substring(eq + 1));
            if (presigned && name == "X-Amz-Signature")
            {
                continue;
            }

            pairs.Add((UriEncode(name, keepSlash: false), UriEncode(value, keepSlash: false)));
        }

        return string.Join(
            "&",
            pairs.OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal).Select(p => p.Name + "=" + p.Value));
    }

    /// <summary>
    /// The canonical request as the bytes its client hashed: a header value's characters are the bytes
    /// it was sent as (ISO-8859-1), so S3 hashes them as sent. A character no byte stands for can only
    /// come from a caller in this process, which signed the text as UTF-8.
    /// </summary>
    public static byte[] CanonicalBytes(string canonical)
    {
        var bytes = new byte[canonical.Length];
        for (var i = 0; i < canonical.Length; i++)
        {
            if (canonical[i] > '\u00ff')
            {
                return Encoding.UTF8.GetBytes(canonical);
            }

            bytes[i] = (byte)canonical[i];
        }

        return bytes;
    }

    /// <summary>
    /// SigV4's canonical header value (already trimmed): each run of whitespace inside it, TABs
    /// included, folded to one space.
    /// </summary>
    public static string CollapseSpaces(string value)
    {
        if (value.IndexOf("  ", StringComparison.Ordinal) < 0 && value.IndexOfAny(Tab) < 0)
        {
            return value;
        }

        var text = new StringBuilder(value.Length);
        var space = false;
        foreach (var c in value)
        {
            if (c is ' ' or '\t')
            {
                if (!space)
                {
                    text.Append(' ');
                }

                space = true;
            }
            else
            {
                text.Append(c);
                space = false;
            }
        }

        return text.ToString();
    }

    /// <summary>SigV4's URI encoding: unreserved characters stay, everything else is <c>%XX</c> of its UTF-8 bytes.</summary>
    public static string UriEncode(string value, bool keepSlash)
    {
        var text = new StringBuilder(value.Length);
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            var c = (char)b;
            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_' or '.' or '~' || (keepSlash && c == '/'))
            {
                text.Append(c);
            }
            else
            {
                text.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return text.ToString();
    }

    /// <summary>Parses SigV4's <c>yyyyMMddTHHmmssZ</c>.</summary>
    public static bool TryParseAmzDate(string text, out DateTime value) =>
        DateTime.TryParseExact(text, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out value);

    /// <summary>The lower-case hexadecimal SHA-256 of <paramref name="data"/>.</summary>
    public static string HexSha256(ReadOnlySpan<byte> data) => S3Checksums.Hex(SHA256.HashData(data.ToArray()));

    /// <summary>The <c>Credential</c>, <c>SignedHeaders</c> and <c>Signature</c> of an <c>Authorization</c> header; null for any it lacks.</summary>
    public static (string? Credential, string? SignedHeaders, string? Signature) ParseAuthorization(string authorization)
    {
        string? credential = null, signedHeaders = null, signature = null;
        foreach (var part in authorization.Substring(Algorithm.Length + 1).Split(','))
        {
            var pair = part.Trim();
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var value = pair.Substring(eq + 1).Trim();
            switch (pair.Substring(0, eq).Trim())
            {
                case "Credential":
                    credential = value;
                    break;
                case "SignedHeaders":
                    signedHeaders = value;
                    break;
                case "Signature":
                    signature = value;
                    break;
            }
        }

        return (credential, signedHeaders, signature);
    }
}
