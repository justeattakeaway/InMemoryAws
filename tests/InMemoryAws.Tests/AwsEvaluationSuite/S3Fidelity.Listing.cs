using System.Xml.Linq;
using Amazon.S3.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the listing ports share: a page's common prefixes and keys in the order S3 returned them
/// (<c>_prefixes(resp)</c>, <c>_keys(resp)</c>), and listings read off the wire, for what the .NET SDK
/// rewrites: it decodes the keys of a url-encoded listing it asked for and fills in a V1
/// <c>NextMarker</c> S3 left out, where botocore leaves both as S3 wrote them.
/// </summary>
public static class S3Listing
{
    /// <summary><c>_prefixes(resp)</c> of a ListObjectsV2 page.</summary>
    public static List<string> Prefixes(ListObjectsV2Response response) => [.. response?.CommonPrefixes ?? []];

    /// <summary><c>_keys(resp)</c> of a ListObjectsV2 page.</summary>
    public static List<string> Keys(ListObjectsV2Response response) => [.. (response?.S3Objects ?? []).Select(o => o.Key)];

    /// <summary><c>_prefixes(resp)</c> of a ListObjects (version 1) page.</summary>
    public static List<string> Prefixes(ListObjectsResponse response) => [.. response?.CommonPrefixes ?? []];

    /// <summary><c>_keys(resp)</c> of a ListObjects (version 1) page.</summary>
    public static List<string> Keys(ListObjectsResponse response) => [.. (response?.S3Objects ?? []).Select(o => o.Key)];

    /// <summary>
    /// A raw (path-style, unsigned) <c>GET /{bucket}?{query}</c> listing, its document as S3 wrote it;
    /// a refusal fails the check.
    /// </summary>
    public static async Task<RawListing> Get(FidelityContext ctx, string bucket, string query)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        using var response = await ctx.RawHttpClient(AwsServiceType.S3).GetAsync(new Uri($"{bucket}?{query}", UriKind.Relative), ctx.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(ctx.CancellationToken);
        Ensure(response.IsSuccessStatusCode, $"GET {bucket}?{query} failed: {(int)response.StatusCode} {text}");
        return new RawListing(XElement.Parse(text));
    }

    /// <summary>A query string from its parameters, each value escaped.</summary>
    public static string Query(params (string Name, string? Value)[] parameters) =>
        string.Join("&", parameters.Where(p => p.Value is not null).Select(p => p.Value == string.Empty ? p.Name : $"{p.Name}={Uri.EscapeDataString(p.Value!)}"));
}

/// <summary>A listing document as S3 wrote it.</summary>
public sealed record RawListing(XElement Root)
{
    private static readonly XNamespace Ns = "http://s3.amazonaws.com/doc/2006-03-01/";

    /// <summary><c>resp.get(name)</c>: a top-level member's text, or null when S3 left it out.</summary>
    public string? Member(string name) => (string?)Root.Element(Ns + name);

    /// <summary>Whether S3 wrote the top-level member at all (<c>name in resp</c>).</summary>
    public bool Has(string name) => Root.Element(Ns + name) is not null;

    /// <summary><c>resp["IsTruncated"]</c>.</summary>
    public bool IsTruncated => Member("IsTruncated") == "true";

    /// <summary>The <c>Key</c> of every <paramref name="element"/> (<c>Contents</c>, <c>Version</c>, <c>DeleteMarker</c>), in document order.</summary>
    public List<string> Keys(string element = "Contents") =>
        [.. Root.Elements(Ns + element).Select(e => (string)e.Element(Ns + "Key")!)];

    /// <summary>The <c>Prefix</c> of every <c>CommonPrefixes</c> entry, in document order.</summary>
    public List<string> Prefixes() =>
        [.. Root.Elements(Ns + "CommonPrefixes").Select(e => (string)e.Element(Ns + "Prefix")!)];
}
