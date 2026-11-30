// Translated from behavioral/s3/check_cors_allowed_header_with_two_wildcards_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-allowed-header-with-two-wildcards-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsAllowedHeaderWithTwoWildcardsRejected
{
    private const string Origin = "https://app.example.com";
    private const string Key = "shared/notes.txt";
    private const string KeptPattern = "x-amz-meta-*";
    private const string TwoWildcards = "x-*-meta-*";
    private const string Neighbour = "x-*";
    private const string MetaHeader = "x-amz-meta-colour";
    private const string OtherHeader = "x-shop-meta-size";

    /// <summary>
    /// An AllowedHeaders pattern with two wildcards is refused and the stored CORS rule keeps
    /// governing preflights; the one-wildcard neighbour is accepted and widens what preflights allow.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ManageCorsUsing.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-allowed-header-with-two-wildcards-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await CreateBucket(ctx, "sim2real-cors-wild-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "cross-origin notes" });
        var url = ObjectUrl(ctx, bucket, Key);

        await PutCorsRules(s3, bucket, Rule(KeptPattern));
        var allowed = await PreflightUntil(ctx, url, MetaHeader, 200);
        Ensure(
            allowed.GetValueOrDefault("access-control-allow-origin") == Origin,
            $"preflight Access-Control-Allow-Origin was {Py.Repr(allowed.GetValueOrDefault("access-control-allow-origin"))}");
        Ensure(
            allowed.GetValueOrDefault("access-control-allow-headers") == MetaHeader,
            $"preflight Access-Control-Allow-Headers was {Py.Repr(allowed.GetValueOrDefault("access-control-allow-headers"))}");
        await PreflightUntil(ctx, url, OtherHeader, 403);

        var refused = await ErrorPair(
            () => PutCorsRules(s3, bucket, Rule(TwoWildcards)),
            "expected the CORS configuration to be refused, it was stored");
        var expected = ("InvalidRequest", $"AllowedHeader \"{TwoWildcards}\" can not have more than one wildcard.");
        Ensure(refused == expected, $"two-wildcard AllowedHeader answered {Repr(refused)}, expected {Repr(expected)}");

        var headersStored = (await StoredCorsRules(s3, bucket)).Select(r => r.AllowedHeaders).ToList();
        Ensure(
            headersStored.Count == 1 && headersStored[0].SequenceEqual([KeptPattern]),
            $"after the refusal GetBucketCors holds AllowedHeaders {Py.Repr(headersStored)}, expected only the earlier [{Py.Repr(KeptPattern)}]");
        var still = await PreflightUntil(ctx, url, MetaHeader, 200);
        Ensure(
            still.GetValueOrDefault("access-control-allow-headers") == MetaHeader,
            $"the kept rule's preflight now allows {Py.Repr(still.GetValueOrDefault("access-control-allow-headers"))}");
        var blocked = await PreflightUntil(ctx, url, OtherHeader, 403);
        Ensure(!blocked.ContainsKey("access-control-allow-origin"), $"a header only the refused pattern matches got CORS headers: {HeadersRepr(blocked)}");

        await PutCorsRules(s3, bucket, Rule(Neighbour));
        headersStored = [.. (await StoredCorsRules(s3, bucket)).Select(r => r.AllowedHeaders)];
        Ensure(
            headersStored.Count == 1 && headersStored[0].SequenceEqual([Neighbour]),
            $"the one-wildcard neighbour stored AllowedHeaders {Py.Repr(headersStored)}, expected [[{Py.Repr(Neighbour)}]]");
        var widened = await PreflightUntil(ctx, url, OtherHeader, 200);
        Ensure(
            widened.GetValueOrDefault("access-control-allow-headers") == OtherHeader,
            $"under {Py.Repr(Neighbour)} the preflight allowed {Py.Repr(widened.GetValueOrDefault("access-control-allow-headers"))}, expected {Py.Repr(OtherHeader)}");
    }

    private static CORSRule Rule(string headerPattern) => new()
    {
        AllowedOrigins = [Origin],
        AllowedMethods = ["GET", "PUT"],
        AllowedHeaders = [headerPattern],
        MaxAgeSeconds = 60,
    };

    /// <summary><c>_preflight_until(ctx, url, header, status)</c>: polls every second, for max(20, min(90, time left - 60)) seconds.</summary>
    private static async Task<Dictionary<string, string>> PreflightUntil(FidelityContext ctx, string url, string header, int status)
    {
        var budget = Math.Max(20.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0));
        var (_, headers, _) = await PollUntil(
            () => S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(Origin, "PUT", header)),
            answer => answer.Status == status,
            TimeSpan.FromSeconds(budget),
            TimeSpan.FromSeconds(1),
            last => $"preflight for {Py.Repr(header)} answered {last.Status}, expected {status}; headers {HeadersRepr(last.Headers)}");
        return headers;
    }
}
