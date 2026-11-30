using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the CORS preflight ports share: putting and reading a bucket's rules, a preflight's request
/// headers, and S3's refusal of a preflight no rule allows.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>The message of the <c>AccessForbidden</c> S3 answers a preflight no rule allows (its spelling).</summary>
    public const string CorsRequestNotAllowed =
        "CORSResponse: This CORS request is not allowed. This is usually because the evalution of "
        + "Origin, request method / Access-Control-Request-Method or Access-Control-Request-Headers "
        + "are not whitelisted by the resource's CORS spec.";

    /// <summary><c>s3.put_bucket_cors(Bucket=bucket, CORSConfiguration={"CORSRules": rules})</c>.</summary>
    public static Task PutCorsRules(IAmazonS3 s3, string bucket, params CORSRule[] rules)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutCORSConfigurationAsync(new PutCORSConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new CORSConfiguration { Rules = [.. rules] },
        });
    }

    /// <summary><c>s3.get_bucket_cors(Bucket=bucket)["CORSRules"]</c>.</summary>
    public static async Task<List<CORSRule>> StoredCorsRules(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return (await s3.GetCORSConfigurationAsync(new GetCORSConfigurationRequest { BucketName = bucket })).Configuration?.Rules ?? [];
    }

    /// <summary>A preflight's request headers: <c>Origin</c>, the method, and the request headers it asks for (when any).</summary>
    public static Dictionary<string, string> PreflightAsking(string origin, string method, string? requestHeaders = null)
    {
        var headers = new Dictionary<string, string> { ["Origin"] = origin, ["Access-Control-Request-Method"] = method };
        if (requestHeaders is not null)
        {
            headers["Access-Control-Request-Headers"] = requestHeaders;
        }

        return headers;
    }

    /// <summary>A header dict as Python's <c>repr</c> shows it.</summary>
    public static string HeadersRepr(IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        return "{" + string.Join(", ", headers.Select(h => $"{Py.Repr(h.Key)}: {Py.Repr(h.Value)}")) + "}";
    }
}
