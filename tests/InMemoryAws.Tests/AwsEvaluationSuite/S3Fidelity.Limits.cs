using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;
using InMemoryAws.Http;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the key, metadata and multipart limit ports share.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>[u["Key"] for page in s3.get_paginator("list_multipart_uploads").paginate(Bucket=..., Prefix=...) for u in page.get("Uploads", [])]</c>.
    /// </summary>
    public static async Task<List<string>> OpenUploadKeys(IAmazonS3 s3, string bucket, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var keys = new List<string>();
        string? keyMarker = null;
        string? uploadIdMarker = null;
        while (true)
        {
            var page = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest
            {
                BucketName = bucket,
                Prefix = prefix,
                KeyMarker = keyMarker,
                UploadIdMarker = uploadIdMarker,
            });
            keys.AddRange((page.MultipartUploads ?? []).Select(u => u.Key));
            if (page.IsTruncated != true)
            {
                return keys;
            }

            keyMarker = page.NextKeyMarker;
            uploadIdMarker = page.NextUploadIdMarker;
        }
    }

    /// <summary>
    /// The members of the error document a raw (path style, unsigned) request is answered with, by
    /// element name: botocore's <c>exc.response["Error"]</c>, which keeps the extra members
    /// (<c>Size</c>, <c>MaxSizeAllowed</c>, ...) the .NET SDK drops.
    /// </summary>
    public static async Task<Dictionary<string, string>> RawErrorMembers(
        FidelityContext ctx, HttpMethod method, string pathAndQuery, IReadOnlyDictionary<string, string>? headers = null, byte[]? body = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        using var request = new HttpRequestMessage(method, new Uri(pathAndQuery, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
        }

        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await ctx.RawHttpClient(AwsServiceType.S3).SendAsync(request, ctx.CancellationToken);
        return ErrorMembers(await response.Content.ReadAsByteArrayAsync(ctx.CancellationToken));
    }

    /// <summary>The elements of an S3 error document by name (empty when the body is not XML).</summary>
    public static Dictionary<string, string> ErrorMembers(byte[] body)
    {
        var members = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var stream = new MemoryStream(body);
            foreach (var element in XDocument.Load(stream).Root?.Elements() ?? [])
            {
                members[element.Name.LocalName] = element.Value;
            }
        }
        catch (System.Xml.XmlException)
        {
        }

        return members;
    }
}
