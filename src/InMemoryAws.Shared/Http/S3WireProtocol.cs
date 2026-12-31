using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using InMemoryAws.Iam;
using InMemoryAws.S3;

namespace InMemoryAws.Http;

/// <summary>
/// S3 over its REST-XML protocol: the method, the path (bucket and key) and the query string name the
/// operation, and a request's members come from the path, the query, headers and the body.
/// Transport-neutral, so the library's HTTP handler and the server answer alike. The generated half
/// (<c>S3WireProtocol.g.cs</c>) routes and binds; this half decodes the body, answers errors as S3's
/// XML error document, and adds the headers every S3 response carries.
/// </summary>
internal static partial class S3WireProtocol
{
    private static readonly RandomNumberGenerator Random = RandomNumberGenerator.Create();

    /// <summary>
    /// Serves one request, against <paramref name="cloud"/>. Only cancellation escapes: every failure
    /// is answered with S3's error document (or, for a HEAD request, the error's status alone).
    /// </summary>
    public static S3WireResponse Handle(S3WireRequest request, InMemoryAwsCloud cloud, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (InternalS3Client.ServeWebsite(request, cloud) is { } website)
        {
            return website;
        }

        var response = new S3WireResponse();
        var requestId = NewRequestId();
#if NET
        System.Diagnostics.Activity? activity = null;
#endif
        Exception? failure = null;

        // A browser's preflight is anonymous: one sent to a presigned URL carries the signature of the
        // request it asks about, which S3 doesn't check.
        var preflight = request.Method == "OPTIONS" && request.PathKind != S3PathKind.Service;
        request.Call = preflight ? null : ApiCall.Begin(cloud);
        try
        {
            var access = preflight ? null : S3RequestAuthentication.Check(request, cloud) ?? CallerAccess.OfRoot(cloud, request.Call);

            S3ChunkedBody.Decode(request);

            // S3's front end refuses a NUL in an object key before any operation sees it: a bare 400,
            // with no error document.
            if (request.Key is { } key && key.Contains('\0', StringComparison.Ordinal))
            {
                throw new S3Exception(BareRefusal, "A NUL in an object key.", HttpStatusCode.BadRequest);
            }

            // So does a path whose ../ segments climb above its root; ones that stay within it are part
            // of the key, stored as written.
            if (ClimbsAboveRoot(request.RawPath))
            {
                throw new S3Exception(BareRefusal, "A path climbing above its root.", HttpStatusCode.BadRequest);
            }

            // A multipart upload is addressed by its key: naming an upload with no key is refused.
            if (!preflight && request.PathKind == S3PathKind.Bucket && request.HasQuery("uploadId"))
            {
                throw S3Errors.InvalidRequest("A key must be specified");
            }

            var operation = preflight ? "PreflightRequest" : OperationOf(request);
            if (operation is null)
            {
                throw S3Errors.MethodNotAllowed(request.Method, request.PathKind switch
                {
                    S3PathKind.Service => "SERVICE",
                    S3PathKind.Bucket => "BUCKET",
                    _ => "OBJECT",
                });
            }

            request.Operation = operation;
            VerifyBodyChecksum(request, operation);
#if NET
            activity = WireTracing.Start("S3", operation);
#endif
            var client = new InternalS3Client(cloud, request.Region) { Request = request, RequestId = requestId, Access = access };
            if (operation == "PreflightRequest")
            {
                client.AnswerPreflight(response);
            }
            else
            {
                if (operation == "PostObject")
                {
                    client.PostObject(request, response);
                }
                else
                {
                    Dispatch(operation, request, client, response);
                    client.NoteConfigurationWrite(operation);
                }

                InternalS3Client.AddCorsHeaders(request, cloud, response);
            }

            foreach (var header in client.ResponseHeaders)
            {
                response.SetHeader(header.Key, header.Value);
            }

            if (client.ResponseStatus is { } status)
            {
                response.Status = status;
            }

            // A part or byte range of an object is Partial Content.
            if (operation is "GetObject" or "HeadObject" or "GetPart" && response.Header("Content-Range") is not null)
            {
                response.Status = 206;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (S3Exception ex) when (ex.ErrorCode == BareRefusal)
        {
            failure = ex;
            response = new S3WireResponse { Status = (int)ex.StatusCode };
        }
        catch (S3Exception ex)
        {
            failure = ex;
            response = Error(ex.ErrorCode ?? "InternalError", ex.Message, ex.StatusCode, ex.Details, ex.Headers, requestId);
            InternalS3Client.AddDirectoryBucketRegion(request, cloud, response);

            // A refusal of an actual cross-origin request carries the CORS rule's grant, as a success does.
            if (!preflight)
            {
                InternalS3Client.AddCorsHeaders(request, cloud, response);
            }
        }
        catch (AwsServiceException ex)
        {
            failure = ex;
            response = Error(ex.ErrorCode ?? "InternalError", ex.Message, ex.StatusCode, [], [], requestId);
            if (!preflight)
            {
                InternalS3Client.AddCorsHeaders(request, cloud, response);
            }
        }
#pragma warning disable CA1031 // Any other failure is an internal error, answered in the protocol.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failure = ex;
            response = Error("InternalError", "We encountered an internal error. Please try again.", HttpStatusCode.InternalServerError, [], [], requestId);
        }

        // One refused before it was routed is recorded too.
        if (request.Call is { } call && (request.Operation ?? OperationOf(request)) is { } name)
        {
            call.Complete(AwsServiceName.S3, name, failure);
        }

#if NET
        WireTracing.Complete(activity, (HttpStatusCode)response.Status, failure);
        activity?.Dispose();
#endif
        response.SetHeader("x-amz-request-id", requestId);
        response.SetHeader("x-amz-id-2", NewHostId());
        response.SetHeader("Date", S3Wire.FormatTimestamp(cloud.TimeProvider.GetUtcNow().UtcDateTime, "rfc822"));
        response.SetHeader("Server", "AmazonS3");
        if (request.Method == "HEAD" || response.Status is 204 or 304)
        {
            response.OmitBody = true;
        }

        return response;
    }

    /// <summary>The operation a request names; null when S3 has none for its method.</summary>
    private static string? OperationOf(S3WireRequest request) =>
        IsDirectoryBucketControl(request) && request.PathKind == S3PathKind.Service && request.Method == "GET" ? "ListDirectoryBuckets"
        : InternalS3Client.IsPostObject(request) ? "PostObject"
        : Route(request);

    /// <summary>Whether a <c>..</c> segment of <paramref name="rawPath"/> leaves it above <c>/</c>.</summary>
    private static bool ClimbsAboveRoot(string rawPath)
    {
        if (rawPath.IndexOf("..", StringComparison.Ordinal) < 0)
        {
            return false;
        }

        var depth = 0;
        foreach (var segment in rawPath.Split('/').Skip(1))
        {
            depth += segment == ".." ? -1 : 1;
            if (depth < 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The code of a refusal S3 answers with its status alone: no error document.</summary>
    private const string BareRefusal = "<bare>";

    /// <summary>Whether the request was sent to S3 Express's control endpoint (<c>s3express-control.{region}.amazonaws.com</c>).</summary>
    private static bool IsDirectoryBucketControl(S3WireRequest request) =>
        request.Host.StartsWith("s3express-control.", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The operations that check a request's <c>x-amz-checksum-*</c> headers themselves, because the
    /// checksum belongs to the data they store (or, completing an upload, to the whole object).
    /// </summary>
    private static readonly HashSet<string> OperationsCheckingTheirOwnChecksums = new(StringComparer.Ordinal)
    {
        "PutObject", "UploadPart", "PutObjectAnnotation", "CompleteMultipartUpload", "WriteGetObjectResponse",
        "PostObject", "PreflightRequest",
    };

    /// <summary>
    /// The S3 Metadata operations, whose endpoint ignores an <c>x-amz-sdk-checksum-algorithm</c> hint
    /// naming no algorithm S3 supports.
    /// </summary>
    private static readonly HashSet<string> OperationsIgnoringTheChecksumAlgorithmHint = new(StringComparer.Ordinal)
    {
        "CreateBucketMetadataConfiguration", "CreateBucketMetadataTableConfiguration",
        "UpdateBucketMetadataAnnotationTableConfiguration", "UpdateBucketMetadataInventoryTableConfiguration",
        "UpdateBucketMetadataJournalTableConfiguration",
    };

    /// <summary>
    /// Any other request's body (a configuration document, a restore request) is checked against its
    /// <c>Content-MD5</c> and the one <c>x-amz-checksum-*</c> header it carries: two of those are
    /// <c>InvalidRequest</c>, a mismatch <c>BadDigest</c>. The <c>x-amz-sdk-checksum-algorithm</c> hint is
    /// not what S3 checks, but one naming no supported algorithm is <c>InvalidRequest</c> (except on the
    /// S3 Metadata operations).
    /// </summary>
    private static void VerifyBodyChecksum(S3WireRequest request, string operation)
    {
        if (OperationsCheckingTheirOwnChecksums.Contains(operation))
        {
            return;
        }

        if (request.Header("x-amz-sdk-checksum-algorithm") is { } hint
            && S3Checksums.Normalize(hint) is null
            && !OperationsIgnoringTheChecksumAlgorithmHint.Contains(operation))
        {
            throw S3Errors.InvalidRequest("Value for x-amz-sdk-checksum-algorithm header is invalid.");
        }

        InternalS3Client.VerifyContentMd5(request.Header("Content-MD5"), request.Body.Span);

        string? algorithm = null;
        string? sent = null;
        foreach (var candidate in S3Checksums.AllAlgorithms)
        {
            if (request.Header(S3Checksums.HeaderName(candidate)) is not { } value)
            {
                continue;
            }

            if (algorithm is not null)
            {
                throw S3Errors.InvalidRequest("Expecting a single x-amz-checksum- header. Multiple checksum Types are not allowed.");
            }

            algorithm = candidate;
            sent = value;
        }

        if (algorithm is null)
        {
            return;
        }

        var expected = S3Checksums.ComputeBytes(algorithm, request.Body.Span);
        byte[] sentBytes;
        try
        {
            sentBytes = Convert.FromBase64String(sent!);
        }
        catch (FormatException)
        {
            throw S3Errors.InvalidRequest($"Value for {S3Checksums.HeaderName(algorithm)} header is invalid.");
        }

        if (sentBytes.Length != expected.Length)
        {
            throw S3Errors.InvalidRequest($"Value for {S3Checksums.HeaderName(algorithm)} header is invalid.");
        }

        if (!sentBytes.AsSpan().SequenceEqual(expected))
        {
            throw S3Errors.BadDigest($"The {algorithm} you specified did not match the calculated checksum.");
        }
    }

    /// <summary>S3's error document, over whatever the operation wrote so far.</summary>
    private static S3WireResponse Error(
        string code,
        string message,
        HttpStatusCode status,
        IReadOnlyList<KeyValuePair<string, string>> details,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        string requestId)
    {
        var response = new S3WireResponse { Status = (int)status };
        foreach (var header in headers)
        {
            response.SetHeader(header.Key, header.Value);
        }

        if (status == HttpStatusCode.NotModified)
        {
            return response;
        }

        var writer = response.StartXml();
        writer.RootNamespace = false;
        writer.StartElement("Error");
        writer.Element("Code", code);
        writer.Element("Message", message);
        foreach (var detail in details)
        {
            writer.Element(detail.Key, detail.Value);
        }

        writer.Element("RequestId", requestId);
        writer.Element("HostId", NewHostId());
        writer.EndElement();
        return response;
    }

    /// <summary>A request id as S3 writes one: 16 upper-case hexadecimal digits.</summary>
    private static string NewRequestId()
    {
        var bytes = new byte[8];
        Random.GetBytes(bytes);
        var text = new StringBuilder(16);
        foreach (var b in bytes)
        {
            text.Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>An extended request id (<c>x-amz-id-2</c>, <c>HostId</c>): 48 random bytes in base64.</summary>
    private static string NewHostId()
    {
        var bytes = new byte[48];
        Random.GetBytes(bytes);
        return Convert.ToBase64String(bytes);
    }
}

/// <summary>
/// The <c>aws-chunked</c> content encoding SDKs stream S3 uploads with: the body is a series of
/// <c>size;chunk-signature=...\r\ndata\r\n</c> chunks ending with a zero-size chunk, followed by
/// trailing headers (the checksum the SDK computed while sending). Decoding replaces the body with
/// the data, moves the trailers into the headers, and removes <c>aws-chunked</c> from
/// <c>Content-Encoding</c>, so the operations see the request as if it had been sent whole.
/// </summary>
internal static class S3ChunkedBody
{
    /// <summary>The fewest bytes a signed chunk may hold, unless it is the last with data.</summary>
    private const int MinimumChunkSize = 8192;

    public static void Decode(S3WireRequest request)
    {
        var sha = request.Header("x-amz-content-sha256");
        var encoding = request.Header("Content-Encoding");
        var chunked = (sha is not null && sha.StartsWith("STREAMING-", StringComparison.Ordinal))
            || (encoding is not null && encoding.Split(',').Any(e => string.Equals(e.Trim(), "aws-chunked", StringComparison.OrdinalIgnoreCase)));
        if (!chunked || request.Body.Length == 0)
        {
            return;
        }

        var body = request.Body.Span;
        var data = new MemoryStream(body.Length);
        var signedChunks = sha is not null && sha.StartsWith("STREAMING-AWS4-", StringComparison.Ordinal);
        var previousSize = MinimumChunkSize;
        var position = 0;
        while (true)
        {
            var lineEnd = IndexOfCrLf(body, position);
            if (lineEnd < 0)
            {
                throw Incomplete();
            }

            var header = Encoding.ASCII.GetString(body.Slice(position, lineEnd - position).ToArray());
            var semicolon = header.IndexOf(';', StringComparison.Ordinal);
            var sizeText = (semicolon < 0 ? header : header.Substring(0, semicolon)).Trim();
            if (!int.TryParse(sizeText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size) || size < 0)
            {
                throw Incomplete();
            }

            position = lineEnd + 2;
            if (size == 0)
            {
                break;
            }

            if (signedChunks && previousSize < MinimumChunkSize)
            {
                throw new S3Exception("InvalidChunkSizeError", "Only the last chunk is allowed to have a size less than 8192 bytes", HttpStatusCode.Forbidden);
            }

            previousSize = size;
            if (position + size > body.Length)
            {
                throw Incomplete();
            }

            data.Write(body.Slice(position, size).ToArray(), 0, size);
            position += size;
            if (position + 2 <= body.Length && body[position] == '\r' && body[position + 1] == '\n')
            {
                position += 2;
            }
        }

        if (long.TryParse(request.Header("x-amz-decoded-content-length"), NumberStyles.None, CultureInfo.InvariantCulture, out var declared) && data.Length < declared)
        {
            throw new S3Exception(
                "IncompleteBody",
                "You did not provide the number of bytes specified by the Content-Length HTTP header",
                HttpStatusCode.BadRequest,
                ("NumberBytesExpected", declared.ToString(CultureInfo.InvariantCulture)),
                ("NumberBytesProvided", data.Length.ToString(CultureInfo.InvariantCulture)));
        }

        // Trailing headers, one per line, up to an empty line or the end.
        while (position < body.Length)
        {
            var lineEnd = IndexOfCrLf(body, position);
            var line = Encoding.ASCII.GetString(body.Slice(position, (lineEnd < 0 ? body.Length : lineEnd) - position).ToArray());
            position = lineEnd < 0 ? body.Length : lineEnd + 2;
            if (line.Length == 0)
            {
                continue;
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                var name = line.Substring(0, colon).Trim();
                if (!string.Equals(name, "x-amz-trailer-signature", StringComparison.OrdinalIgnoreCase))
                {
                    request.SetHeader(name, line.Substring(colon + 1).Trim());
                }
            }
        }

        var decoded = data.ToArray();
        request.ReplaceBody(decoded);
        request.SetHeader("Content-Length", decoded.Length.ToString(CultureInfo.InvariantCulture));
        if (encoding is not null)
        {
            var remaining = encoding.Split(',')
                .Select(e => e.Trim())
                .Where(e => e.Length > 0 && !string.Equals(e, "aws-chunked", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (remaining.Count == 0)
            {
                request.RemoveHeader("Content-Encoding");
            }
            else
            {
                request.SetHeader("Content-Encoding", string.Join(",", remaining));
            }
        }
    }

    private static int IndexOfCrLf(ReadOnlySpan<byte> body, int start)
    {
        for (var i = start; i + 1 < body.Length; i++)
        {
            if (body[i] == '\r' && body[i + 1] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static S3Exception Incomplete() =>
        new("IncompleteBody", "The request body terminated unexpectedly", HttpStatusCode.BadRequest);
}
