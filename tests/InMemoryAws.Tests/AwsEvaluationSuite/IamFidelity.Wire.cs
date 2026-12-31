using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;
using InMemoryAws.Http;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Raw requests of the Query protocol IAM and STS speak, for checks that build them by hand: signed with
/// the checks' own credentials, not signed at all, or presigned.
/// </summary>
public static partial class IamFidelity
{
    /// <summary>
    /// POSTs a form-encoded request to <paramref name="service"/>'s regional endpoint and reads its status
    /// and body; it is SigV4-signed with the checks' credentials when <paramref name="signed"/>.
    /// </summary>
    internal static async Task<(int Status, string Text)> PostForm(FidelityContext ctx, AwsServiceType service, string form, bool signed = true)
    {
        var http = ctx.RawHttpClient(service);
        var body = Encoding.UTF8.GetBytes(form);
        using var request = new HttpRequestMessage(HttpMethod.Post, http.BaseAddress);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        if (signed)
        {
            var name = SigningName(service);
            var amzDate = S3Fidelity.AmzDate(FidelityTime.UtcNow.UtcDateTime);
            var canonicalRequest = string.Join(
                "\n",
                "POST",
                "/",
                "",
                $"content-type:application/x-www-form-urlencoded\nhost:{http.BaseAddress!.Host}\nx-amz-date:{amzDate}\n",
                "content-type;host;x-amz-date",
                S3Fidelity.Sha256Hex(body));
            var (scope, signature) = Sign(ctx, name, amzDate, canonicalRequest);
            request.Headers.TryAddWithoutValidation("X-Amz-Date", amzDate);
            request.Headers.TryAddWithoutValidation(
                "Authorization",
                $"AWS4-HMAC-SHA256 Credential={S3Fidelity.AccessKey}/{scope}, SignedHeaders=content-type;host;x-amz-date, Signature={signature}");
        }

        using var response = await http.SendAsync(request, ctx.CancellationToken);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(ctx.CancellationToken));
    }

    /// <summary>GETs <paramref name="url"/>, a presigned request to <paramref name="service"/>: its status and body.</summary>
    internal static async Task<(int Status, string Text)> GetUrl(FidelityContext ctx, AwsServiceType service, string url)
    {
        using var response = await ctx.RawHttpClient(service).GetAsync(new Uri(url), ctx.CancellationToken);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(ctx.CancellationToken));
    }

    /// <summary>
    /// <c>generate_presigned_url(...)</c>: the URL of a GET of <paramref name="action"/>, signed in its query
    /// string for <paramref name="expiresIn"/> seconds.
    /// </summary>
    internal static string PresignedUrl(FidelityContext ctx, AwsServiceType service, string action, string version, int expiresIn)
    {
        var name = SigningName(service);
        var endpoint = ctx.RawHttpClient(service).BaseAddress!;
        var amzDate = S3Fidelity.AmzDate(FidelityTime.UtcNow.UtcDateTime);
        var query = string.Join("&", new Dictionary<string, string>
        {
            ["Action"] = action,
            ["Version"] = version,
            ["X-Amz-Algorithm"] = "AWS4-HMAC-SHA256",
            ["X-Amz-Credential"] = $"{S3Fidelity.AccessKey}/{Scope(ctx, name, amzDate)}",
            ["X-Amz-Date"] = amzDate,
            ["X-Amz-Expires"] = expiresIn.ToString(CultureInfo.InvariantCulture),
            ["X-Amz-SignedHeaders"] = "host",
        }.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={S3Fidelity.Quote(p.Value, "")}"));
        var canonicalRequest = string.Join("\n", "GET", "/", query, $"host:{endpoint.Host}\n", "host", S3Fidelity.EmptySha256);
        return $"{endpoint}?{query}&X-Amz-Signature={Sign(ctx, name, amzDate, canonicalRequest).Signature}";
    }

    /// <summary><c>root.findtext(".//{*}name")</c>: the text of the first element called <paramref name="name"/>, whatever its namespace, or null.</summary>
    internal static string? FindText(XElement root, string name) =>
        root.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    private static (string Scope, string Signature) Sign(FidelityContext ctx, string service, string amzDate, string canonicalRequest)
    {
        var scope = Scope(ctx, service, amzDate);
        var stringToSign = string.Join("\n", "AWS4-HMAC-SHA256", amzDate, scope, S3Fidelity.Sha256Hex(Encoding.UTF8.GetBytes(canonicalRequest)));
        return (scope, S3Fidelity.HmacHex(S3Fidelity.SigningKey(S3Fidelity.SecretKey, amzDate[..8], ctx.Region, service), stringToSign));
    }

    private static string Scope(FidelityContext ctx, string service, string amzDate) => $"{amzDate[..8]}/{ctx.Region}/{service}/aws4_request";

    private static string SigningName(AwsServiceType service) => service == AwsServiceType.Iam ? "iam" : "sts";
}
