// Translated from behavioral/s3/check_cors_preflight_names_only_the_requested_subset_of_the_allowed_headers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-names-only-the-requested-subset-of-the-allowed-headers</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightNamesOnlyTheRequestedSubsetOfTheAllowedHeaders
{
    private const string Check = "cors-preflight-names-only-the-requested-subset-of-the-allowed-headers";
    private const string Site = "https://docs.example.org";
    private const string PathKey = "pages/index.html";
    private static readonly List<string> Listed = ["content-type", "x-amz-meta-owner", "x-amz-meta-label", "cache-control"];

    /// <summary>
    /// A preflight's Access-Control-Allow-Headers names only the requested headers the rule allows,
    /// never the rule's whole AllowedHeaders list, and a header-free preflight is granted none.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ManageCorsUsing.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-names-only-the-requested-subset-of-the-allowed-headers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-corssub-", Check);
        await PutCorsRules(s3, bucket, new CORSRule { AllowedOrigins = [Site], AllowedMethods = ["GET", "PUT"], AllowedHeaders = [.. Listed] });
        var stored = (await StoredCorsRules(s3, bucket))[0].AllowedHeaders;
        Ensure(stored.SequenceEqual(Listed), $"GetBucketCors returned AllowedHeaders {Py.Repr(stored)}");
        var url = ObjectUrl(ctx, bucket, PathKey);

        var one = PreflightAsking(Site, "PUT", "x-amz-meta-label");
        var (_, headers, _) = await UntilPreflightStatus(ctx, url, one, 200, budgetSeconds: 60);
        var granted = HeaderTokens(headers.GetValueOrDefault("access-control-allow-headers"));
        Ensure(granted.SetEquals(["x-amz-meta-label"]), $"asking one listed header granted {Py.Repr(granted.ToList())}");

        var two = PreflightAsking(Site, "PUT", "cache-control,content-type");
        var (status, twoHeaders, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, two);
        Ensure(status == 200, $"asking two listed headers answered {status}: {Head(body, 300)}");
        granted = HeaderTokens(twoHeaders.GetValueOrDefault("access-control-allow-headers"));
        Ensure(granted.SetEquals(["cache-control", "content-type"]), $"asking two listed headers granted {Py.Repr(granted.ToList())}");
        Ensure(
            HeaderTokens(twoHeaders.GetValueOrDefault("access-control-allow-methods")).SetEquals(["get", "put"]),
            $"Access-Control-Allow-Methods was {Py.Repr(twoHeaders.GetValueOrDefault("access-control-allow-methods"))}");

        var none = PreflightAsking(Site, "GET");
        (status, headers, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, none);
        Ensure(status == 200, $"a header-free preflight answered {status}: {Head(body, 300)}");
        Ensure(
            headers.GetValueOrDefault("access-control-allow-origin") == Site,
            $"the header-free preflight's Allow-Origin was {Py.Repr(headers.GetValueOrDefault("access-control-allow-origin"))}");
        Ensure(
            !headers.ContainsKey("access-control-allow-headers"),
            $"a preflight asking no headers was granted {Py.Repr(headers.GetValueOrDefault("access-control-allow-headers"))}");
    }
}
