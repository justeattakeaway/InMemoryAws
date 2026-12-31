#if !ASPNETCORE
using System.Collections.Concurrent;
using InMemoryAws.Http;
#endif
using System.Net;
#if ASPNETCORE
using Microsoft.AspNetCore.Http;
#endif

namespace InMemoryAws;

/// <summary>
/// Who made an SQS request, as far as the request shows it: the SigV4 access key it was signed
/// with (none for an unsigned request) and the address it came from.
/// </summary>
/// <remarks>
/// A request signed with an access key the cloud issued is its user's or session's, whose policies
/// decide on it (<see cref="Iam.CallerAccess"/>). Any other signed request acts for an account (the account root): the
/// account named by an access key that is a 12-digit account id, as the server uses them to pick
/// an account, and otherwise the cloud's own account. An unsigned request, which is what
/// <c>CreateSqsClient()</c> sends, is served as the queue's owner, as it always has been.
/// </remarks>
internal sealed class SqsCaller
{
    /// <summary>A caller with no request behind it: the raw client, or code inside the library.</summary>
    public static readonly SqsCaller Unsigned = new(accessKeyId: null, sourceIp: null);

    /// <summary>The request header X-Ray passes a trace on in.</summary>
    private const string TraceHeaderName = "X-Amzn-Trace-Id";

    /// <summary>Where a request handed straight to the in-memory handler comes from.</summary>
    private static readonly IPAddress InProcessAddress = IPAddress.Loopback;

#if !ASPNETCORE
    private const int MaxCachedUnsignedCallers = 64;
    private static readonly ConcurrentDictionary<string, SqsCaller> UnsignedByEndpoint = new(StringComparer.Ordinal);
#endif

    private SqsCaller(string? accessKeyId, IPAddress? sourceIp, string? endpoint = null, string? traceHeader = null)
    {
        AccessKeyId = accessKeyId;
        SourceIp = sourceIp;
        Endpoint = endpoint;
        TraceHeader = traceHeader;
    }

    /// <summary>The access key the request was signed with, or <see langword="null"/> when it was not signed.</summary>
    public string? AccessKeyId { get; }

    /// <summary>Whether the request was signed.</summary>
    public bool IsSigned => AccessKeyId is not null;

    /// <summary>The address the request came from (<c>aws:SourceIp</c>), when known.</summary>
    public IPAddress? SourceIp { get; }

    /// <summary>
    /// The endpoint the request was sent to, as scheme and authority without a trailing slash
    /// (<c>https://sqs.us-east-1.amazonaws.com</c>), when known: SQS names it when it refuses a
    /// QueueUrl that endpoint does not serve.
    /// </summary>
    public string? Endpoint { get; }

    /// <summary>
    /// The request's <c>X-Amzn-Trace-Id</c> header, when it sent one: SQS stores it as the
    /// <c>AWSTraceHeader</c> of each message the request sends that names none of its own.
    /// </summary>
    public string? TraceHeader { get; }

    /// <summary>
    /// Whether the caller is known to be exactly the account's root user: it signed with an account
    /// id for its access key. Any other caller stands in for code that runs as some user or role of
    /// the account, which the library does not know.
    /// </summary>
    public bool IsKnownPrincipal => AccessKeyId is { } key && AwsAccountId.IsValid(key);

    /// <summary>The account the caller acts for.</summary>
    public string AccountId(InMemoryAwsCloud cloud) =>
        AccessKeyId is { } key && AwsAccountId.IsValid(key) ? key : cloud.CurrentAccountId;

    /// <summary>The caller's ARN, as an authorization error names it.</summary>
    public string Arn(InMemoryAwsCloud cloud) => $"arn:aws:iam::{AccountId(cloud)}:root";

    /// <summary>
    /// The <c>SenderId</c> SQS stamps on a message this caller sends: the IAM user id of a signed
    /// caller (what <c>sts:GetCallerIdentity</c> answers as <c>UserId</c>), which for an account's
    /// root user is the account id. An unsigned caller keeps the library's long-standing account id.
    /// </summary>
    public string SenderId(InMemoryAwsCloud cloud) =>
        AccessKeyId is { } key && !AwsAccountId.IsValid(key) ? cloud.CurrentUserId : AccountId(cloud);

    /// <summary>A caller signed with <paramref name="accessKeyId"/>, for tests.</summary>
    internal static SqsCaller Signed(string accessKeyId, IPAddress? sourceIp = null) =>
        new(accessKeyId, sourceIp ?? InProcessAddress);

#if !ASPNETCORE
    /// <summary>The caller behind a request handed to the in-memory HTTP handler, which arrives from loopback.</summary>
    public static SqsCaller FromRequest(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var authorization = AwsRequestRegion.GetSingleOrJoinedHeader(request, "Authorization");
        var query = request.RequestUri is { IsAbsoluteUri: true } uri ? uri.Query : null;
        var accessKeyId = ExtractAccessKeyId(authorization, query);
        var endpoint = request.RequestUri is { IsAbsoluteUri: true } absUri
            ? absUri.GetLeftPart(UriPartial.Authority)
            : null;
        var traceHeader = AwsRequestRegion.GetSingleOrJoinedHeader(request, TraceHeaderName);
        if (traceHeader is not null)
        {
            return new SqsCaller(accessKeyId, InProcessAddress, endpoint, traceHeader);
        }

        if (accessKeyId is null && endpoint is not null)
        {
            if (UnsignedByEndpoint.TryGetValue(endpoint, out var cached))
            {
                return cached;
            }

            var created = new SqsCaller(accessKeyId: null, InProcessAddress, endpoint);
            if (UnsignedByEndpoint.Count < MaxCachedUnsignedCallers)
            {
                UnsignedByEndpoint.TryAdd(endpoint, created);
            }

            return created;
        }

        return new SqsCaller(accessKeyId, InProcessAddress, endpoint);
    }
#else
    /// <summary>The caller behind a request the server received.</summary>
    public static SqsCaller FromHttpContext(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var remote = context.Connection.RemoteIpAddress;
        if (remote is { IsIPv4MappedToIPv6: true })
        {
            remote = remote.MapToIPv4();
        }

        var traceHeader = context.Request.Headers[TraceHeaderName].ToString();
        return new SqsCaller(
            ExtractAccessKeyId(context.Request.Headers.Authorization.ToString(), context.Request.QueryString.Value),
            remote ?? InProcessAddress,
            $"{context.Request.Scheme}://{context.Request.Host}",
            traceHeader.Length == 0 ? null : traceHeader);
    }
#endif

    /// <summary>
    /// The access key id of a SigV4 request: from <c>Credential=</c> in the <c>Authorization</c>
    /// header, or from a presigned URL's <c>X-Amz-Credential</c> parameter.
    /// </summary>
    internal static string? ExtractAccessKeyId(string? authorization, string? query)
    {
        if (!string.IsNullOrEmpty(authorization))
        {
            const string marker = "Credential=";
            var start = authorization!.IndexOf(marker, StringComparison.Ordinal);
            if (start >= 0)
            {
                start += marker.Length;
                var end = authorization.IndexOf('/', start);
                if (end > start)
                {
                    return authorization[start..end];
                }
            }
        }

        if (!string.IsNullOrEmpty(query))
        {
            foreach (var pair in query!.TrimStart('?').Split('&'))
            {
                const string parameter = "X-Amz-Credential=";
                if (pair.StartsWith(parameter, StringComparison.OrdinalIgnoreCase))
                {
                    var credential = Uri.UnescapeDataString(pair[parameter.Length..]);
                    var slash = credential.IndexOf('/', StringComparison.Ordinal);
                    if (slash > 0)
                    {
                        return credential[..slash];
                    }
                }
            }
        }

        return null;
    }
}
