using System.Globalization;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using InMemoryAws.Http;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the multipart manifest ports share: CompleteMultipartUpload bodies as boto3 writes them, with
/// any member of a part entry left out (the .NET SDK sorts its parts and always writes both members),
/// sent raw so the answer's error members and headers can be read.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>MultipartUpload={"Parts": parts}</c> as botocore serializes it: one <c>Part</c> element per
    /// entry, in the order given, holding only the members the entry has.
    /// </summary>
    public static string ManifestXml(params (int? PartNumber, string? ETag)[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var xml = new StringBuilder("<CompleteMultipartUpload xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">");
        foreach (var (number, etag) in parts)
        {
            xml.Append("<Part>");
            if (etag is not null)
            {
                xml.Append("<ETag>").Append(System.Security.SecurityElement.Escape(etag)).Append("</ETag>");
            }

            if (number is not null)
            {
                xml.Append("<PartNumber>").Append(number.Value.ToString(CultureInfo.InvariantCulture)).Append("</PartNumber>");
            }

            xml.Append("</Part>");
        }

        return xml.Append("</CompleteMultipartUpload>").ToString();
    }

    /// <summary>
    /// An object request with a body, sent raw (path style, unsigned), answered as <see cref="RawObject"/>
    /// answers: status, headers, body and the error document's members. A null <paramref name="body"/>
    /// sends none.
    /// </summary>
    public static async Task<RawS3Answer> RawObjectWithBody(
        FidelityContext ctx,
        HttpMethod method,
        string bucket,
        string key,
        string? query,
        string? body,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var path = $"{bucket}/{Uri.EscapeDataString(key)}" + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/xml");
        }

        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await ctx.RawHttpClient(AwsServiceType.S3).SendAsync(request, ctx.CancellationToken);
        var answered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var header in response.Headers.Concat(response.Content.Headers))
        {
            answered[header.Key.ToLowerInvariant()] = string.Join(", ", header.Value);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(ctx.CancellationToken);
        var fields = bytes.Length == 0 ? null : XmlFields(bytes);
        var isError = (int)response.StatusCode >= 300 || fields?.ContainsKey("Code") == true && !fields.ContainsKey("Location");
        return new RawS3Answer((int)response.StatusCode, answered, bytes, isError ? fields : null);
    }

    /// <summary>
    /// <c>s3.complete_multipart_upload(...)</c> with <paramref name="body"/> as its XML (null: no body),
    /// sent raw; returns the raw answer, a refusal included.
    /// </summary>
    public static Task<RawS3Answer> CompleteRaw(
        FidelityContext ctx, string bucket, string key, string uploadId, string? body, IReadOnlyDictionary<string, string>? headers = null) =>
        RawObjectWithBody(ctx, HttpMethod.Post, bucket, key, "uploadId=" + Uri.EscapeDataString(uploadId), body, headers);

    /// <summary>
    /// <c>(err["Code"], err["Message"], HTTPStatusCode)</c> of a raw answer that must be a refusal; a
    /// success fails the check with <paramref name="onSuccess"/>.
    /// </summary>
    public static (string? Code, string? Message, int Status) Refused(RawS3Answer answer, string onSuccess = "expected a ClientError, but the call SUCCEEDED")
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (answer.Error is null)
        {
            throw FidelityAssert.Fail(onSuccess);
        }

        return (answer.Member("Code"), answer.Member("Message"), answer.Status);
    }

    /// <summary><c>[(p["PartNumber"], p["ETag"]) for p in s3.list_parts(...).get("Parts", [])]</c>.</summary>
    public static async Task<List<(int? PartNumber, string? ETag)>> ListedParts(IAmazonS3 s3, string bucket, string key, string uploadId)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        return [.. parts.Select(p => (p.PartNumber, p.ETag))];
    }

    /// <summary><c>[(p["PartNumber"], p["ETag"], p["Size"]) for p in s3.list_parts(...).get("Parts", [])]</c>.</summary>
    public static async Task<List<(int? PartNumber, string? ETag, long? Size)>> ListedPartSizes(IAmazonS3 s3, string bucket, string key, string uploadId)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        return [.. parts.Select(p => (p.PartNumber, p.ETag, p.Size))];
    }

    /// <summary>
    /// <c>ctx.published_url_mismatch(url, labels=(bucket,), path=pattern)</c>: why <paramref name="url"/>
    /// doesn't name an object: not an http(s) URL with a host, a host without <paramref name="bucket"/>
    /// as one of its labels, or a path (as written, still percent-encoded) that doesn't match
    /// <paramref name="pathPattern"/> whole. Null when it names the object.
    /// </summary>
    public static string? PublishedObjectUrlMismatch(string? url, string bucket, string pathPattern)
    {
        if (FidelityContext.PublishedUrlMismatch(url) is { } shape)
        {
            return shape;
        }

        var uri = new Uri(url!);
        if (!uri.Host.Split('.').Contains(bucket, StringComparer.Ordinal))
        {
            return $"the host '{uri.Host}' has no label '{bucket}'";
        }

        var afterScheme = url!.IndexOf("://", StringComparison.Ordinal) + 3;
        var slash = url.IndexOf('/', afterScheme);
        var path = slash < 0 ? string.Empty : url[slash..];
        var end = path.IndexOfAny(['?', '#']);
        path = end < 0 ? path : path[..end];
        return System.Text.RegularExpressions.Regex.IsMatch(path, "^(?:" + pathPattern + ")$")
            ? null
            : $"the path '{path}' does not match '{pathPattern}'";
    }

    /// <summary>The message S3 gives NoSuchUpload on a general purpose bucket.</summary>
    public const string NoSuchUploadMessage =
        "The specified upload does not exist. The upload ID may be invalid, or the upload may have been aborted or completed.";

    /// <summary>The message S3 gives MalformedXML.</summary>
    public const string MalformedXmlMessage =
        "The XML you provided was not well-formed or did not validate against our published schema";
}
