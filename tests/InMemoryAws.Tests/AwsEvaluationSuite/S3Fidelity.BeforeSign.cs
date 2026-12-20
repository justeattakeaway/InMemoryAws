using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime.Internal;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the checks' <c>before-sign</c> and <c>before-call</c> handlers do to a request, for a client
/// from <see cref="FidelityContext.S3ClientBeforeSign"/>: read its body, rewrite its headers, or send
/// a value as written where the .NET SDK would correct it.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>Whether a <c>before-sign</c> hook's request is a DeleteObjects (<c>before-sign.s3.DeleteObjects</c>).</summary>
    public static bool IsDeleteObjects(IRequest request) => request?.OriginalRequest is DeleteObjectsRequest;

    /// <summary>
    /// The request checksum botocore sends for <c>ChecksumAlgorithm=XXHASH64</c>, <c>XXHASH3</c> or
    /// <c>XXHASH128</c> on an operation with a body (DeleteObjects), which the .NET SDK refuses to
    /// compute: removes the SDK's own <c>x-amz-checksum-*</c> header, then sets
    /// <c>x-amz-checksum-{algorithm}</c> to the body's digest and names the algorithm in
    /// <c>x-amz-sdk-checksum-algorithm</c>. The request itself must leave ChecksumAlgorithm unset.
    /// </summary>
    public static void StampChecksum(IRequest request, string algorithm)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(algorithm);
        foreach (var name in request.Headers.Keys.Where(k => k.StartsWith("x-amz-checksum-", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            request.Headers.Remove(name);
        }

        SetRequestHeader(request, "x-amz-sdk-checksum-algorithm", algorithm);
        SetRequestHeader(request, "x-amz-checksum-" + algorithm.ToLowerInvariant(), AnnotationChecksum(algorithm, RequestBody(request)));
    }

    /// <summary>A request header's value, whatever the case of its name; null when absent.</summary>
    public static string? RequestHeader(IRequest request, string name)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary>
    /// <c>del request.headers[name]; request.headers[name] = value</c>: sets a header, replacing any of
    /// that name in any case; a null <paramref name="value"/> only removes it.
    /// </summary>
    public static void SetRequestHeader(IRequest request, string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(request);
        foreach (var existing in request.Headers.Keys.Where(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            request.Headers.Remove(existing);
        }

        if (value is not null)
        {
            request.Headers[name] = value;
        }
    }

    /// <summary>
    /// The marshalled request body botocore's <c>request.body</c> holds: the request's content, or
    /// its content stream read whole (and rewound).
    /// </summary>
    public static byte[] RequestBody(IRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content is { Length: > 0 } content)
        {
            return content;
        }

        if (request.ContentStream is { CanSeek: true } stream)
        {
            var position = stream.Position;
            stream.Position = 0;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            stream.Position = position;
            return copy.ToArray();
        }

        throw new InvalidOperationException("the request has no body to read");
    }

    /// <summary>
    /// Replaces <paramref name="oldText"/> with <paramref name="newText"/> in the request's body (once;
    /// it must be there), and recomputes the body's <c>Content-MD5</c> and <c>x-amz-checksum-*</c>
    /// headers, so the request goes out as boto3 would send the value: the .NET SDK corrects some
    /// values to the case of its constants (<c>enabled</c> to <c>Enabled</c>) before sending them.
    /// </summary>
    public static void ReplaceInRequestBody(IRequest request, string oldText, string newText)
    {
        ArgumentNullException.ThrowIfNull(request);
        var text = Encoding.UTF8.GetString(RequestBody(request));
        var at = text.IndexOf(oldText, StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidOperationException($"the request body holds no {oldText}: {text}");
        }

        var body = Encoding.UTF8.GetBytes(string.Concat(text.AsSpan(0, at), newText, text.AsSpan(at + oldText.Length)));
        request.Content = body;
        request.ContentStream = null;
        if (RequestHeader(request, "Content-Length") is not null)
        {
            SetRequestHeader(request, "Content-Length", body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (RequestHeader(request, "x-amz-content-sha256") is { } payloadHash && !payloadHash.Contains("PAYLOAD", StringComparison.Ordinal))
        {
            SetRequestHeader(request, "x-amz-content-sha256", Convert.ToHexStringLower(SHA256.HashData(body)));
        }

        if (RequestHeader(request, "Content-MD5") is not null)
        {
            SetRequestHeader(request, "Content-MD5", Convert.ToBase64String(Md5(body)));
        }

        foreach (var (header, compute) in new (string, Func<byte[], string>)[]
        {
            ("x-amz-checksum-crc32", Crc32B64),
            ("x-amz-checksum-crc32c", Crc32CB64),
            ("x-amz-checksum-crc64nvme", Crc64NvmeB64),
            ("x-amz-checksum-sha1", Sha1B64),
            ("x-amz-checksum-sha256", Sha256B64),
            ("x-amz-checksum-md5", b => Convert.ToBase64String(Md5(b))),
            ("x-amz-checksum-sha512", b => Convert.ToBase64String(SHA512.HashData(b))),
        })
        {
            if (RequestHeader(request, header) is not null)
            {
                SetRequestHeader(request, header, compute(body));
            }
        }
    }
}
