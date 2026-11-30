// Translated from behavioral/s3/check_cors_preflight_under_a_star_allowed_header_grants_every_requested_header.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-under-a-star-allowed-header-grants-every-requested-header</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightUnderAStarAllowedHeaderGrantsEveryRequestedHeader
{
    private const string Check = "cors-preflight-under-a-star-allowed-header-grants-every-requested-header";
    private const string Site = "https://shop.example.org";
    private const string PathKey = "inbox/report.txt";
    private static readonly string[] Asked = ["content-type", "x-amz-meta-reviewer", "x-request-trace"];

    /// <summary>
    /// A rule whose AllowedHeaders is "*" grants a preflight for any request headers, naming each
    /// requested header back; the cross-origin PUT that follows is answered with the allowed origin
    /// and stores its metadata.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ManageCorsUsing.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-under-a-star-allowed-header-grants-every-requested-header")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-corsstar-", Check);
        await PutCorsRules(s3, bucket, new CORSRule { AllowedOrigins = [Site], AllowedMethods = ["PUT"], AllowedHeaders = ["*"] });
        var url = ObjectUrl(ctx, bucket, PathKey);

        var asked = PreflightAsking(Site, "PUT", string.Join(",", Asked));
        var (_, headers, _) = await UntilPreflightStatus(ctx, url, asked, 200, budgetSeconds: 60);
        var granted = HeaderTokens(headers.GetValueOrDefault("access-control-allow-headers"));
        Ensure(
            granted.SetEquals(Asked),
            $"Access-Control-Allow-Headers named {Py.Repr(granted.ToList())}, expected exactly {Py.Repr(Asked.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            headers.GetValueOrDefault("access-control-allow-origin") == Site,
            $"Access-Control-Allow-Origin was {Py.Repr(headers.GetValueOrDefault("access-control-allow-origin"))}");
        Ensure(
            HeaderTokens(headers.GetValueOrDefault("access-control-allow-methods")).SetEquals(["put"]),
            $"Access-Control-Allow-Methods was {Py.Repr(headers.GetValueOrDefault("access-control-allow-methods"))}");

        // A different header set on the same rule is granted the same way: nothing is pre-listed.
        var (status, otherHeaders, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(Site, "PUT", "x-amz-meta-shelf"));
        Ensure(status == 200, $"a preflight asking only x-amz-meta-shelf answered {status}: {Head(body, 300)}");
        granted = HeaderTokens(otherHeaders.GetValueOrDefault("access-control-allow-headers"));
        Ensure(granted.SetEquals(["x-amz-meta-shelf"]), $"the second preflight granted {Py.Repr(granted.ToList())}");

        var putUrl = Presign(
            ctx,
            "PUT",
            bucket,
            PathKey,
            300,
            pathStyle: true,
            signedHeaders: new Dictionary<string, string> { ["content-type"] = "text/plain", ["x-amz-meta-reviewer"] = "kim" });
        (status, headers, body) = await Send(
            ctx,
            "PUT",
            putUrl,
            new Dictionary<string, string> { ["Origin"] = Site, ["Content-Type"] = "text/plain", ["x-amz-meta-reviewer"] = "kim" },
            Encoding.UTF8.GetBytes("quarterly"));
        Ensure(status == 200, $"the cross-origin presigned PUT answered {status}: {Head(body, 300)}");
        Ensure(
            headers.GetValueOrDefault("access-control-allow-origin") == Site,
            $"the cross-origin PUT's Access-Control-Allow-Origin was {Py.Repr(headers.GetValueOrDefault("access-control-allow-origin"))}");
        var head = await s3.GetObjectMetadataAsync(bucket, PathKey);
        var metadata = head.Metadata.Keys.ToDictionary(k => k.Replace("x-amz-meta-", string.Empty, StringComparison.Ordinal), k => (object?)head.Metadata[k]);
        Ensure(Py.Equal(metadata, Dict(("reviewer", "kim"))), $"the stored metadata is {Py.Repr(metadata)}");
        Ensure(head.Headers.ContentType == "text/plain", $"the stored type is {Py.Repr(head.Headers.ContentType)}");
    }
}
