// Translated from behavioral/s3/check_cors_preflight_serves_each_rules_stored_max_age_and_exposed_headers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-serves-each-rules-stored-max-age-and-exposed-headers</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightServesEachRulesStoredMaxAgeAndExposedHeaders
{
    private const string Check = "cors-preflight-serves-each-rules-stored-max-age-and-exposed-headers";
    private const string Key = "assets/report.json";
    private const string Editor = "https://editor.example.com";
    private const string Viewer = "https://viewer.example.org";

    private static CORSRule[] Rules() =>
    [
        new CORSRule
        {
            Id = "editor-writes",
            AllowedOrigins = [Editor],
            AllowedMethods = ["PUT", "GET"],
            AllowedHeaders = ["x-amz-meta-*", "content-type"],
            ExposeHeaders = ["ETag", "x-amz-version-id"],
            MaxAgeSeconds = 1200,
        },
        new CORSRule
        {
            Id = "viewer-reads",
            AllowedOrigins = [Viewer],
            AllowedMethods = ["GET"],
        },
    ];

    /// <summary>A rule as boto3's dict shows it: only the members it carries.</summary>
    private static string RuleRepr(CORSRule rule)
    {
        var parts = new List<string>();
        void List(string name, List<string>? values)
        {
            if (values is { Count: > 0 })
            {
                parts.Add($"'{name}': {Py.Repr(values)}");
            }
        }

        if (rule.Id is not null)
        {
            parts.Add($"'ID': {Py.Repr(rule.Id)}");
        }

        List("AllowedHeaders", rule.AllowedHeaders);
        List("AllowedMethods", rule.AllowedMethods);
        List("AllowedOrigins", rule.AllowedOrigins);
        List("ExposeHeaders", rule.ExposeHeaders);
        if (rule.MaxAgeSeconds is { } age)
        {
            parts.Add($"'MaxAgeSeconds': {age}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }

    private static string RulesRepr(IEnumerable<CORSRule> rules) => "[" + string.Join(", ", rules.Select(RuleRepr)) + "]";

    private static Dictionary<string, string> CorsView(Dictionary<string, string> headers) =>
        headers.Where(h => h.Key.StartsWith("access-control-", StringComparison.Ordinal) || h.Key == "vary")
            .ToDictionary(h => h.Key, h => h.Value, StringComparer.Ordinal);

    /// <summary>The first 200 answer to the preflight; a new CORS configuration can take a moment to apply.</summary>
    private static async Task<Dictionary<string, string>> Granted(FidelityContext ctx, string url, string origin, string method, string? requestHeaders = null) =>
        (await S3Fidelity.PollUntil(
            () => S3Fidelity.Send(ctx, "OPTIONS", url, S3Fidelity.PreflightAsking(origin, method, requestHeaders)),
            a => a.Status == 200,
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(2),
            a => $"the preflight from {origin} for {method} stayed {a.Status}: {S3Fidelity.HeadersRepr(a.Headers)}")).Headers;

    /// <summary>
    /// GetBucketCors returns each rule with exactly its own fields, and a preflight matched by a
    /// rule carries that rule's MaxAgeSeconds and ExposeHeaders, and none from the other rule.
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-serves-each-rules-stored-max-age-and-exposed-headers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cma-", tags: [new Tag { Key = "sim2real", Value = Check }]);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "{\"rows\": 3}", ContentType = "application/json" });
        await S3Fidelity.PutCorsRules(s3, bucket, Rules());
        var stored = await S3Fidelity.StoredCorsRules(s3, bucket);
        Ensure(RulesRepr(stored) == RulesRepr(Rules()), $"GetBucketCors returned {RulesRepr(stored)}, expected the rules as written {RulesRepr(Rules())}");

        var url = S3Fidelity.ObjectUrl(ctx, bucket, Key);
        var editor = CorsView(await Granted(ctx, url, Editor, "PUT", "x-amz-meta-owner,content-type"));
        var want = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["access-control-allow-origin"] = Editor,
            ["access-control-allow-methods"] = "PUT, GET",
            ["access-control-allow-headers"] = "x-amz-meta-owner, content-type",
            ["access-control-expose-headers"] = "ETag, x-amz-version-id",
            ["access-control-max-age"] = "1200",
            ["access-control-allow-credentials"] = "true",
            ["vary"] = "Origin, Access-Control-Request-Headers, Access-Control-Request-Method",
        };
        Ensure(S3Fidelity.SameHeaders(editor, want), $"the editor-rule preflight answered {S3Fidelity.HeadersRepr(editor)}, expected {S3Fidelity.HeadersRepr(want)}");

        var viewer = CorsView(await Granted(ctx, url, Viewer, "GET"));
        want = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["access-control-allow-origin"] = Viewer,
            ["access-control-allow-methods"] = "GET",
            ["access-control-allow-credentials"] = "true",
            ["vary"] = "Origin, Access-Control-Request-Headers, Access-Control-Request-Method",
        };
        Ensure(S3Fidelity.SameHeaders(viewer, want), $"the viewer-rule preflight answered {S3Fidelity.HeadersRepr(viewer)}, expected {S3Fidelity.HeadersRepr(want)}");
    }
}
