// Translated from behavioral/s3/check_cors_preflight_header_outside_a_prefix_wildcard_allowed_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-header-outside-a-prefix-wildcard-allowed-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightHeaderOutsideAPrefixWildcardAllowedHeaderRejected
{
    private const string Check = "cors-preflight-header-outside-a-prefix-wildcard-allowed-header-rejected";
    private const string Site = "https://portal.example.net";
    private const string PathKey = "drafts/notes.md";

    /// <summary>
    /// An AllowedHeader "x-amz-meta-*" grants any header under that prefix, but a preflight that also
    /// asks for a header outside it is refused 403 AccessForbidden until a rule allows that header.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ManageCorsUsing.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-header-outside-a-prefix-wildcard-allowed-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-corspfx-", Check);
        await PutCorsRules(s3, bucket, Rule("x-amz-meta-*"));
        var url = ObjectUrl(ctx, bucket, PathKey);

        var inside = PreflightAsking(Site, "PUT", "x-amz-meta-author,x-amz-meta-stage");
        var (_, headers, _) = await UntilPreflightStatus(ctx, url, inside, 200, budgetSeconds: 60);
        var granted = HeaderTokens(headers.GetValueOrDefault("access-control-allow-headers"));
        Ensure(granted.SetEquals(["x-amz-meta-author", "x-amz-meta-stage"]), $"headers under the prefix were granted as {Py.Repr(granted.ToList())}");

        var mixed = PreflightAsking(Site, "PUT", "x-amz-meta-author,x-trace-id");
        var (status, mixedHeaders, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, mixed);
        Ensure(status == 403, $"a preflight asking for x-trace-id answered {status}: {Head(body, 300)}");
        var got = XmlError(body);
        Ensure(
            got == ("AccessForbidden", CorsRequestNotAllowed, "PUT", "OBJECT"),
            $"the refused preflight's (Code, Message, Method, ResourceType) was {Repr(got)}");
        var leaked = Cors(mixedHeaders);
        Ensure(leaked.Count == 0, $"the refused preflight still carried {Py.Repr(leaked)}");

        // Allowing the second prefix as well turns the identical preflight into a grant.
        await PutCorsRules(s3, bucket, Rule("x-amz-meta-*", "x-trace-*"));
        var stored = (await StoredCorsRules(s3, bucket))[0].AllowedHeaders;
        Ensure(stored.SequenceEqual(["x-amz-meta-*", "x-trace-*"]), $"GetBucketCors returned {Py.Repr(stored)}");
        (_, headers, _) = await UntilPreflightStatus(ctx, url, mixed, 200, budgetSeconds: 60);
        granted = HeaderTokens(headers.GetValueOrDefault("access-control-allow-headers"));
        Ensure(granted.SetEquals(["x-amz-meta-author", "x-trace-id"]), $"after allowing x-trace-* the preflight granted {Py.Repr(granted.ToList())}");
    }

    private static CORSRule Rule(params string[] allowedHeaders) =>
        new() { AllowedOrigins = [Site], AllowedMethods = ["PUT"], AllowedHeaders = [.. allowedHeaders] };
}
