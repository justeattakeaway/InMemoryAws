using System.Collections.Concurrent;
#if ASPNETCORE
using Microsoft.AspNetCore.Http;
#endif

namespace InMemoryAws.Http;

/// <summary>
/// Works out which AWS region a request was made in, so the cloud serves it from that region's
/// resources, as each regional AWS endpoint does.
/// </summary>
internal static class AwsRequestRegion
{
    private const string CredentialKey = "Credential=";
    private const int MaxCachedHosts = 256;
    private static readonly ConcurrentDictionary<string, string?> HostRegionCache = new(StringComparer.Ordinal);

#if !ASPNETCORE
    /// <summary>
    /// The region the request names, or <see langword="null"/> when it names none. In order: the
    /// region in the Signature Version 4 credential scope (the <c>Authorization</c> header, or the
    /// <c>X-Amz-Credential</c> query parameter of a presigned request), then the region in an AWS
    /// endpoint host such as <c>sqs.us-west-2.amazonaws.com</c>.
    /// </summary>
    public static string? FromRequest(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authorization = GetSingleOrJoinedHeader(request, "Authorization");
        return request.RequestUri is { IsAbsoluteUri: true } uri
            ? From(authorization, uri.Query, uri.Host)
            : From(authorization, query: null, host: null);
    }

    internal static string? GetSingleOrJoinedHeader(HttpRequestMessage request, string headerName)
    {
        if (!request.Headers.TryGetValues(headerName, out var values))
        {
            return null;
        }

        using var enumerator = values.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return null;
        }

        var first = enumerator.Current;
        if (!enumerator.MoveNext())
        {
            return first;
        }

        var sb = new StringBuilder(first);
        do
        {
            sb.Append(',').Append(enumerator.Current);
        }
        while (enumerator.MoveNext());

        return sb.ToString();
    }
#else
    /// <summary>The region a request the server received names; see <c>FromRequest</c> in the library build.</summary>
    public static string? FromHttpContext(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return From(context.Request.Headers.Authorization.ToString(), context.Request.QueryString.Value, context.Request.Host.Host);
    }
#endif

    internal static string? FromParts(string? authorization, string? query, string? host) =>
        From(authorization, query, host);

    private static string? From(string? authorization, string? query, string? host)
    {
        if (authorization is { Length: > 0 } && FromCredentialScope(authorization) is { } signedRegion)
        {
            return signedRegion;
        }

        if (query is { Length: > 0 })
        {
            var credential = System.Web.HttpUtility.ParseQueryString(query)["X-Amz-Credential"];
            if (credential is not null && FromScope(credential.AsSpan()) is { } presignedRegion)
            {
                return presignedRegion;
            }
        }

        return host is { Length: > 0 } ? FromHostCached(host) : null;
    }

    /// <summary>
    /// The region in a SigV4 <c>Authorization</c> header:
    /// <c>AWS4-HMAC-SHA256 Credential=AKID/20240101/us-east-1/sqs/aws4_request, SignedHeaders=..., Signature=...</c>.
    /// </summary>
    internal static string? FromCredentialScope(string authorization)
    {
        var start = authorization.IndexOf(CredentialKey, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        start += CredentialKey.Length;
        var span = authorization.AsSpan(start);
        var end = span.IndexOfAny(',', ' ');
        return FromScope(end < 0 ? span : span.Slice(0, end));
    }

    /// <summary>The region in a credential: <c>AKID/date/region/service/aws4_request</c>.</summary>
    private static string? FromScope(ReadOnlySpan<char> credential)
    {
        // Expect at least 4 slashes (5 parts), with the region in part index 2.
        var s1 = credential.IndexOf('/');
        if (s1 < 0)
        {
            return null;
        }

        var rest1 = credential.Slice(s1 + 1);
        var s2 = rest1.IndexOf('/');
        if (s2 < 0)
        {
            return null;
        }

        var rest2 = rest1.Slice(s2 + 1);
        var s3 = rest2.IndexOf('/');
        if (s3 < 0)
        {
            return null;
        }

        var region = rest2.Slice(0, s3);
        var rest3 = rest2.Slice(s3 + 1);
        if (rest3.IndexOf('/') < 0)
        {
            return null;
        }

        return IsRegionName(region) ? InternCommonRegion(region) : null;
    }

    private static string? FromHostCached(string host)
    {
        if (HostRegionCache.TryGetValue(host, out var cached))
        {
            return cached;
        }

        var region = FromHost(host);
        if (HostRegionCache.Count < MaxCachedHosts)
        {
            HostRegionCache.TryAdd(host, region);
        }

        return region;
    }

    /// <summary>
    /// The region in an AWS endpoint host: <c>sqs.us-east-1.amazonaws.com</c> (and other partitions'
    /// domains), the legacy <c>us-east-1.queue.amazonaws.com</c>, or a DynamoDB endpoint.
    /// </summary>
    internal static string? FromHost(string host)
    {
        var labels = host.Split('.');
        if (labels.Length >= 4 && labels[0] is "sqs" or "sns" or "events" or "sts" && IsRegionName(labels[1].AsSpan()))
        {
            return labels[1];
        }

        // S3: s3.us-west-2.amazonaws.com, bucket.s3.us-west-2.amazonaws.com, the dash-style
        // s3-us-west-2.amazonaws.com, and S3 Express's s3express-control.us-west-2.amazonaws.com.
        for (var i = 0; i + 2 < labels.Length; i++)
        {
            if (labels[i] is "s3" or "s3express-control" && IsRegionName(labels[i + 1].AsSpan()))
            {
                return labels[i + 1];
            }

            if (labels[i].StartsWith("s3-", StringComparison.Ordinal) && IsRegionName(labels[i].AsSpan(3)))
            {
                return labels[i].Substring(3);
            }
        }

        if (labels.Length >= 4 && labels[1] == "queue" && IsRegionName(labels[0].AsSpan()))
        {
            return labels[0];
        }

        // DynamoDB: dynamodb.us-east-1.amazonaws.com, streams.dynamodb.us-east-1.amazonaws.com, the
        // account-based endpoints SDKs resolve to, 123456789012.ddb.us-east-1.amazonaws.com, and the
        // SearchVectors endpoints, search-dynamodb.us-east-1.amazonaws.com and
        // 123456789012.search-ddb.us-east-1.amazonaws.com.
        if (labels.Length >= 4 && labels[0] is "dynamodb" or "search-dynamodb" && IsRegionName(labels[1].AsSpan()))
        {
            return labels[1];
        }

        if (labels.Length >= 5 && labels[1] is "dynamodb" or "ddb" or "search-ddb" && IsRegionName(labels[2].AsSpan()))
        {
            return labels[2];
        }

        return null;
    }

    /// <summary>A plausible region name: lowercase letters and digits in hyphen-separated parts, e.g. <c>eu-west-2</c>.</summary>
    internal static bool IsRegionName(string value) => IsRegionName(value.AsSpan());

    internal static bool IsRegionName(ReadOnlySpan<char> value)
    {
        if (value.Length is < 4 or > 32 || value[0] == '-' || value[value.Length - 1] == '-')
        {
            return false;
        }

        var hyphenated = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '-')
            {
                hyphenated = true;
            }
            else if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9')))
            {
                return false;
            }
        }

        return hyphenated;
    }

    private static string InternCommonRegion(ReadOnlySpan<char> region) => region switch
    {
        "us-east-1" => "us-east-1",
        "us-east-2" => "us-east-2",
        "us-west-1" => "us-west-1",
        "us-west-2" => "us-west-2",
        "eu-west-1" => "eu-west-1",
        "eu-west-2" => "eu-west-2",
        "eu-central-1" => "eu-central-1",
        "ap-southeast-1" => "ap-southeast-1",
        "ap-southeast-2" => "ap-southeast-2",
        "ap-northeast-1" => "ap-northeast-1",
        _ => region.ToString(),
    };
}
