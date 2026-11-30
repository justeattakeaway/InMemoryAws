// Translated from behavioral/s3/check_cors_preflight_two_rules_grant_each_origin_its_own_methods_and_headers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-two-rules-grant-each-origin-its-own-methods-and-headers</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightTwoRulesGrantEachOriginItsOwnMethodsAndHeaders
{
    private const string Check = "cors-preflight-two-rules-grant-each-origin-its-own-methods-and-headers";
    private const string Storefront = "https://storefront.example.com";
    private const string Backoffice = "https://backoffice.example.org";
    private const string ObjectKey = "catalog/items.csv";

    /// <summary>
    /// A CORS configuration with one rule per origin answers each origin's preflight with that
    /// origin's own rule: its methods, its requested header, its exposed headers and its max age.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/cors.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-two-rules-grant-each-origin-its-own-methods-and-headers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-corsorig-", Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ObjectKey, ContentBody = "sku,qty\nA1,3\n", ContentType = "text/csv" });
        await PutCorsRules(
            s3,
            bucket,
            new CORSRule
            {
                Id = "storefront-writes",
                AllowedOrigins = [Storefront],
                AllowedMethods = ["GET", "PUT"],
                AllowedHeaders = ["x-amz-meta-sku"],
                ExposeHeaders = ["ETag"],
                MaxAgeSeconds = 300,
            },
            new CORSRule
            {
                Id = "backoffice-deletes",
                AllowedOrigins = [Backoffice],
                AllowedMethods = ["DELETE"],
                AllowedHeaders = ["x-amz-meta-reason"],
                MaxAgeSeconds = 900,
            });

        var storedIds = (await StoredCorsRules(s3, bucket)).Select(r => r.Id).ToList();
        Ensure(
            storedIds.SequenceEqual(["storefront-writes", "backoffice-deletes"]),
            $"GetBucketCors returned rule ids {Py.Repr(storedIds)}, expected both rules in order");

        var url = ObjectUrl(ctx, bucket, ObjectKey);

        var (status, got, body) = await PreflightOnceAllowed(ctx, url, Storefront, "PUT", "x-amz-meta-sku");
        Ensure(status == 200, $"storefront PUT preflight answered {status}: {Head(body, 300)}");
        var want = new Dictionary<string, string>
        {
            ["access-control-allow-origin"] = Storefront,
            ["access-control-allow-methods"] = "GET, PUT",
            ["access-control-allow-headers"] = "x-amz-meta-sku",
            ["access-control-expose-headers"] = "ETag",
            ["access-control-max-age"] = "300",
            ["access-control-allow-credentials"] = "true",
        };
        Ensure(SameHeaders(Cors(got), want), $"storefront preflight carried {Py.Repr(Cors(got))}, expected its own rule {HeadersRepr(want)}");

        (status, got, body) = await PreflightOnceAllowed(ctx, url, Backoffice, "DELETE", "x-amz-meta-reason");
        Ensure(status == 200, $"backoffice DELETE preflight answered {status}: {Head(body, 300)}");
        want = new Dictionary<string, string>
        {
            ["access-control-allow-origin"] = Backoffice,
            ["access-control-allow-methods"] = "DELETE",
            ["access-control-allow-headers"] = "x-amz-meta-reason",
            ["access-control-max-age"] = "900",
            ["access-control-allow-credentials"] = "true",
        };
        Ensure(SameHeaders(Cors(got), want), $"backoffice preflight carried {Py.Repr(Cors(got))}, expected its own rule {HeadersRepr(want)}");
    }

    /// <summary>
    /// <c>_preflight_once_allowed</c>: repeats a preflight until it answers 200, for at most 45 s (and at
    /// most a quarter of the time left, but 5 s at least); answers the last one either way.
    /// </summary>
    private static async Task<(int Status, Dictionary<string, string> Headers, byte[] Body)> PreflightOnceAllowed(
        FidelityContext ctx, string url, string origin, string method, string header)
    {
        var budget = Math.Min(45.0, Math.Max(5.0, ctx.TimeLeftSeconds / 4));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var answer = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(origin, method, header));
            if (answer.Status == 200 || clock.Elapsed.TotalSeconds >= budget)
            {
                return answer;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
