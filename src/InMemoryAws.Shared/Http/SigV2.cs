#pragma warning disable CA1308, CA5350 // SigV2 signs lower-case header names, with HMAC-SHA1.
using System.Security.Cryptography;
using System.Text;

namespace InMemoryAws.Http;

/// <summary>
/// AWS Signature Version 2 as S3 takes it: an <c>Authorization: AWS key:signature</c> header, a presigned URL's
/// <c>AWSAccessKeyId</c>, or a form's. boto3 still presigns with it unless told otherwise.
/// </summary>
internal static class SigV2
{
    private const string Scheme = "AWS ";

    /// <summary>The query parameters that are signed with the path; the rest of the query isn't.</summary>
    private static readonly HashSet<string> SignedParameters = new(StringComparer.Ordinal)
    {
        "accelerate", "acl", "analytics", "cors", "defaultObjectAcl", "delete", "inventory", "lifecycle", "location", "logging",
        "metrics", "notification", "object-lock", "partNumber", "policy", "replication", "requestPayment", "response-cache-control",
        "response-content-disposition", "response-content-encoding", "response-content-language", "response-content-type",
        "response-expires", "restore", "select", "select-type", "storageClass", "tagging", "torrent", "uploadId", "uploads",
        "versionId", "versioning", "versions", "website",
    };

    /// <summary>The access key and signature of an <c>Authorization</c> header; null when it isn't a SigV2 one.</summary>
    public static (string AccessKeyId, string Signature)? ParseAuthorization(string? authorization)
    {
        if (authorization is null || !authorization.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return null;
        }

        var credentials = authorization.Substring(Scheme.Length).Trim();
        var colon = credentials.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? (credentials, string.Empty) : (credentials.Substring(0, colon), credentials.Substring(colon + 1));
    }

    /// <summary>The signature of <paramref name="text"/>, a request's string to sign or a form's policy.</summary>
    public static string Sign(string secret, string text)
    {
        using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(SigV4.CanonicalBytes(text)));
    }

    /// <summary>What a request's client signed.</summary>
    /// <param name="request">The request.</param>
    /// <param name="path">Its path, encoded as its client signed it.</param>
    /// <param name="expires">
    /// A presigned URL's <c>Expires</c>, signed instead of a date; null for a request signed in its header. A
    /// presigned URL can carry the headers it was signed with as parameters.
    /// </param>
    public static string StringToSign(S3WireRequest request, string path, string? expires)
    {
        string Header(string name) => ((expires is null ? null : request.Query(name)) ?? request.Header(name) ?? string.Empty).Trim();

        var amzHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var header in request.Headers)
        {
            AddAmz(header.Key, header.Value);
        }

        if (expires is not null)
        {
            foreach (var parameter in request.QueryParameters)
            {
                AddAmz(parameter.Key, parameter.Value ?? string.Empty);
            }
        }

        var text = new StringBuilder()
            .Append(request.Method).Append('\n')
            .Append(Header("content-md5")).Append('\n')
            .Append(Header("content-type")).Append('\n')
            .Append(expires ?? (amzHeaders.ContainsKey("x-amz-date") ? string.Empty : Header("date"))).Append('\n');
        foreach (var header in amzHeaders)
        {
            text.Append(header.Key).Append(':').Append(header.Value).Append('\n');
        }

        if (request.VirtualHosted)
        {
            text.Append('/').Append(request.Bucket);
        }

        text.Append(path);
        var separator = '?';
        foreach (var parameter in request.QueryParameters.Where(p => SignedParameters.Contains(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            text.Append(separator).Append(parameter.Key);
            if (parameter.Value is { } value)
            {
                text.Append('=').Append(value);
            }

            separator = '&';
        }

        return text.ToString();

        void AddAmz(string name, string value)
        {
            if (name.StartsWith("x-amz-", StringComparison.OrdinalIgnoreCase))
            {
                amzHeaders[name.ToLowerInvariant()] = value.Trim();
            }
        }
    }
}
