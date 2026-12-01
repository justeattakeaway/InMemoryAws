// Translated from behavioral/s3/check_cors_preflight_subdomain_wildcard_blocks_unrelated_origin.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Xml.Linq;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-subdomain-wildcard-blocks-unrelated-origin</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightSubdomainWildcardBlocksUnrelatedOrigin
{
    private const string Check = "cors-preflight-subdomain-wildcard-blocks-unrelated-origin";
    private const string Key = "harbor/manifest.json";
    private const string RulePattern = "https://*.harbor.example.com";
    private const string MatchingOrigin = "https://pier.harbor.example.com";
    private const string UnrelatedOrigin = "https://pier.example.net";
    private const string RequestMethod = "GET";

    /// <summary>
    /// A subdomain-wildcard CORS rule echoes Access-Control-Allow-Origin for a matching
    /// subdomain's preflight, and refuses an unrelated origin's preflight with no Access-Control-*
    /// header at all.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/cors.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-subdomain-wildcard-blocks-unrelated-origin")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-behav-bkt-", Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "{\"dock\": \"north\"}", ContentType = "application/json" });
        await PutCorsRules(s3, bucket, new CORSRule { AllowedOrigins = [RulePattern], AllowedMethods = [RequestMethod] });
        var url = ObjectUrl(ctx, bucket, Key);

        var budget = Math.Min(30.0, ctx.TimeLeftSeconds / 3);
        var (status, headers, body) = await PollUntil(
            () => S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(MatchingOrigin, RequestMethod)),
            answer => answer.Status == 200,
            TimeSpan.FromSeconds(budget),
            TimeSpan.FromSeconds(2),
            last => $"preflight for origin {Py.Repr(MatchingOrigin)} answered {last.Status}, not 200, after {budget:F0}s: {Head(last.Body, 300)}");
        Ensure(status == 200, $"the matching subdomain's preflight answered {status}, expected 200: {Head(body, 300)}");
        var echoed = headers.GetValueOrDefault("access-control-allow-origin");
        Ensure(
            echoed == MatchingOrigin,
            $"the matching subdomain's Access-Control-Allow-Origin was {Py.Repr(echoed)}, expected it to echo the requesting origin {Py.Repr(MatchingOrigin)}");

        (status, headers, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(UnrelatedOrigin, RequestMethod));
        Ensure(status == 403, $"the unrelated origin's preflight answered {status}, expected 403: {Head(body, 300)}");
        var fields = RefusalFields(body);
        var refusal = Dict(("Code", "AccessForbidden"), ("Message", CorsRequestNotAllowed), ("Method", RequestMethod), ("ResourceType", "OBJECT"));
        Ensure(Py.Equal(fields, refusal), $"the unrelated origin's refusal body was {Py.Repr(fields)}, expected {Py.Repr(refusal)}");
        var carried = Cors(headers).Keys.ToList();
        Ensure(carried.Count == 0, $"the unrelated origin's refusal carried Access-Control headers {Py.Repr(carried)}, expected none");
    }

    /// <summary><c>_refusal_fields(body)</c>: Code/Message/Method/ResourceType of a preflight refusal body, minus RequestId/HostId.</summary>
    private static Dictionary<string, object?> RefusalFields(byte[] body)
    {
        XElement root;
        try
        {
            root = XElement.Parse(Encoding.UTF8.GetString(body));
        }
        catch (System.Xml.XmlException)
        {
            throw Fail($"the refusal body did not parse as XML: {Head(body, 300)}");
        }

        var fields = new Dictionary<string, object?>();
        foreach (var child in root.Elements())
        {
            if (child.Name.LocalName is not ("RequestId" or "HostId"))
            {
                fields[child.Name.LocalName] = child.HasElements || child.Value.Length > 0 ? child.Value : null;
            }
        }

        return fields;
    }
}
