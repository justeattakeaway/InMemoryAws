using System.Net;
#if ASPNETCORE
using Microsoft.AspNetCore.Http;
#endif

namespace InMemoryAws.Http;

/// <summary>
/// A request as its SigV4 signature sees it, and where it came from: what
/// <see cref="AwsCallerResolver"/> needs to tell who made it.
/// </summary>
internal sealed class AwsSignedRequest
{
    private readonly Dictionary<string, string> _headers;

    public AwsSignedRequest(string method, string path, string query, Dictionary<string, string> headers, ReadOnlyMemory<byte> body)
    {
        Method = method;
        Path = path;
        Query = query;
        _headers = headers;
        Body = body;
    }

    public string Method { get; }

    /// <summary>The path as sent, still percent-encoded.</summary>
    public string Path { get; }

    /// <summary>The query string as sent, without its question mark.</summary>
    public string Query { get; }

    public ReadOnlyMemory<byte> Body { get; }

    public IPAddress SourceIp { get; init; } = IPAddress.Loopback;

    /// <summary>The region the request was signed for, or sent to; <see langword="null"/> when it names none.</summary>
    public string? Region { get; init; }

    public string? Header(string name) => _headers.TryGetValue(name, out var value) ? value : null;

#if !ASPNETCORE
    /// <summary>The request handed to the in-memory handler, which arrives from loopback.</summary>
    public static AwsSignedRequest From(HttpRequestMessage request, ReadOnlyMemory<byte> body)
    {
        ArgumentNullException.ThrowIfNull(request);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
#if NET
        // Read as the client set (and signed) them: parsing would rewrite some.
        foreach (var header in request.Headers.NonValidated)
        {
            headers[header.Key] = header.Value.ToString();
        }

        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers.NonValidated)
            {
                headers[header.Key] = header.Value.ToString();
            }
        }
#else
        foreach (var header in request.Headers)
        {
            headers[header.Key] = string.Join(", ", header.Value);
        }

        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers)
            {
                headers[header.Key] = string.Join(", ", header.Value);
            }
        }
#endif

        var (path, query) = ("/", string.Empty);
        if (request.RequestUri is { IsAbsoluteUri: true } uri)
        {
            (path, query) = (uri.AbsolutePath, uri.Query.TrimStart('?'));
            if (!headers.ContainsKey("Host"))
            {
                headers["Host"] = uri.Authority;
            }
        }

        return new AwsSignedRequest(request.Method.Method, path, query, headers, body)
        {
            Region = AwsRequestRegion.FromRequest(request),
        };
    }
#else
    /// <summary>The address a request the server received came from.</summary>
    public static IPAddress SourceOf(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress ?? IPAddress.Loopback;
        return remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote;
    }

    /// <summary>The request the server received.</summary>
    public static AwsSignedRequest From(HttpContext context, ReadOnlyMemory<byte> body)
    {
        ArgumentNullException.ThrowIfNull(context);
        var request = context.Request;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers)
        {
            headers[header.Key] = header.Value.ToString();
        }

        return new AwsSignedRequest(
            request.Method,
            (request.PathBase + request.Path).ToUriComponent(),
            request.QueryString.HasValue ? request.QueryString.Value![1..] : string.Empty,
            headers,
            body)
        {
            SourceIp = SourceOf(context),
            Region = AwsRequestRegion.FromHttpContext(context),
        };
    }
#endif
}
