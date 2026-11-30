// Translated from behavioral/s3/check_cors_preflight_asking_any_header_of_a_rule_without_allowed_headers_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-asking-any-header-of-a-rule-without-allowed-headers-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightAskingAnyHeaderOfARuleWithoutAllowedHeadersRejected
{
    private const string Check = "cors-preflight-asking-any-header-of-a-rule-without-allowed-headers-rejected";
    private const string Site = "https://editor.example.com";
    private const string PathKey = "assets/logo.svg";

    /// <summary>
    /// A rule that lists no AllowedHeaders grants a header-free DELETE preflight but refuses one that
    /// asks for any request header with 403 AccessForbidden, until the rule allows that header.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ManageCorsUsing.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-asking-any-header-of-a-rule-without-allowed-headers-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-corsbare-", Check);
        await PutCorsRules(s3, bucket, Bare());
        var stored = (await StoredCorsRules(s3, bucket))[0];
        Ensure(stored.AllowedHeaders is null, $"GetBucketCors invented AllowedHeaders: {Py.Repr(stored.AllowedHeaders)}");
        var url = ObjectUrl(ctx, bucket, PathKey);

        var plain = PreflightAsking(Site, "DELETE");
        var (_, headers, _) = await UntilPreflightStatus(ctx, url, plain, 200, budgetSeconds: 60);
        Ensure(
            headers.GetValueOrDefault("access-control-allow-origin") == Site,
            $"the header-free preflight's Allow-Origin was {Py.Repr(headers.GetValueOrDefault("access-control-allow-origin"))}");
        Ensure(
            !headers.ContainsKey("access-control-allow-headers"),
            $"the header-free preflight granted headers {Py.Repr(headers.GetValueOrDefault("access-control-allow-headers"))}");

        // A user-metadata name and a standard header name are refused alike: no header is allowed.
        foreach (var name in new[] { "x-amz-meta-reason", "content-type" })
        {
            var (status, probeHeaders, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(Site, "DELETE", name));
            Ensure(status == 403, $"asking for {name} answered {status}: {Head(body, 300)}");
            var got = XmlError(body);
            Ensure(
                got == ("AccessForbidden", CorsRequestNotAllowed, "DELETE", "OBJECT"),
                $"the preflight asking for {name}: (Code, Message, Method, ResourceType) was {Repr(got)}");
            var leaked = Cors(probeHeaders);
            Ensure(leaked.Count == 0, $"the preflight asking for {name} still carried {Py.Repr(leaked)}");
        }

        var asking = PreflightAsking(Site, "DELETE", "x-amz-meta-reason");

        // Naming the header in the rule turns the identical preflight into a grant.
        var listed = Bare();
        listed.AllowedHeaders = ["x-amz-meta-reason"];
        await PutCorsRules(s3, bucket, listed);
        (_, headers, _) = await UntilPreflightStatus(ctx, url, asking, 200, budgetSeconds: 60);
        var granted = (headers.GetValueOrDefault("access-control-allow-headers") ?? string.Empty).Trim().ToLowerInvariant();
        Ensure(granted == "x-amz-meta-reason", $"after listing the header the grant named {Py.Repr(granted)}");
    }

    private static CORSRule Bare() => new() { AllowedOrigins = [Site], AllowedMethods = ["DELETE"] };
}
