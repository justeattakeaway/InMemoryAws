// Translated from behavioral/s3/check_cors_wildcard_rule_answers_a_named_origin_for_a_method_its_own_rule_lacks.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-wildcard-rule-answers-a-named-origin-for-a-method-its-own-rule-lacks</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsWildcardRuleAnswersANamedOriginForAMethodItsOwnRuleLacks
{
    private const string Check = "cors-wildcard-rule-answers-a-named-origin-for-a-method-its-own-rule-lacks";
    private const string Named = "https://app.example.com";
    private const string Stranger = "http://portal.example.org:8443";
    private const string Key = "page/index.txt";

    /// <summary>
    /// An AllowedOrigins "*" rule matches any origin, also one an earlier rule names when that
    /// rule lacks the method; a method no rule allows is still refused 403 for every origin.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ManageCorsUsing.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-wildcard-rule-answers-a-named-origin-for-a-method-its-own-rule-lacks")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-corsfall-", Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "cross-origin body\n", ContentType = "text/plain" });
        await PutCorsRules(
            s3,
            bucket,
            new CORSRule { AllowedOrigins = [Named], AllowedMethods = ["GET"], MaxAgeSeconds = 45 },
            new CORSRule { AllowedOrigins = ["*"], AllowedMethods = ["PUT", "HEAD"], MaxAgeSeconds = 900 });
        var url = ObjectUrl(ctx, bucket, Key);
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4));
        await PollUntil(
            () => S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(Named, "GET")),
            answer => answer.Status == 200 && answer.Headers.GetValueOrDefault("access-control-allow-origin") == Named,
            TimeSpan.FromSeconds(budget),
            TimeSpan.FromSeconds(2),
            last => $"CORS rules never answered the named origin: {last.Status} {Head(last.Body, 300)}");

        var (status, headers, _) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(Named, "GET"));
        var want = new Dictionary<string, string>
        {
            ["access-control-allow-origin"] = Named,
            ["access-control-allow-methods"] = "GET",
            ["access-control-max-age"] = "45",
            ["access-control-allow-credentials"] = "true",
        };
        Ensure(
            status == 200 && SameHeaders(Cors(headers), want),
            $"the named origin's GET preflight answered {status} {Py.Repr(Cors(headers))}, expected 200 {HeadersRepr(want)}");

        var fallthrough = new Dictionary<string, string>
        {
            ["access-control-allow-origin"] = "*",
            ["access-control-allow-methods"] = "PUT, HEAD",
            ["access-control-max-age"] = "900",
        };
        foreach (var origin in new[] { Named, Stranger })
        {
            (status, headers, _) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(origin, "PUT"));
            Ensure(
                status == 200 && SameHeaders(Cors(headers), fallthrough),
                $"a PUT preflight from {Py.Repr(origin)} answered {status} {Py.Repr(Cors(headers))}, expected the wildcard rule's 200 {HeadersRepr(fallthrough)}");
        }

        foreach (var origin in new[] { Named, Stranger })
        {
            (status, headers, var body) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(origin, "DELETE"));
            Ensure(status == 403, $"a DELETE preflight from {Py.Repr(origin)} answered {status}: {Head(body, 300)}");
            var error = XmlError(body);
            var got = (error.Code, error.Message);
            Ensure(
                got == ("AccessForbidden", CorsRequestNotAllowed),
                $"the DELETE preflight from {Py.Repr(origin)} was refused with {Repr(got)}, expected {Repr(("AccessForbidden", CorsRequestNotAllowed))}");
            Ensure(Cors(headers).Count == 0, $"the refused DELETE preflight from {Py.Repr(origin)} carried {Py.Repr(Cors(headers))}");
        }
    }
}
