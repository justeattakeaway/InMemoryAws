// Translated from behavioral/s3/check_cors_preflight_for_a_method_only_another_origins_rule_allows_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-preflight-for-a-method-only-another-origins-rule-allows-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CorsPreflightForAMethodOnlyAnotherOriginsRuleAllowsRejected
{
    private const string Check = "cors-preflight-for-a-method-only-another-origins-rule-allows-rejected";
    private const string Reader = "https://reader.example.com";
    private const string Editor = "https://editor.example.net";
    private const string Key = "docs/draft.txt";

    /// <summary>
    /// With one CORS rule per origin, a preflight asking for a method or header that only the
    /// other origin's rule allows is refused 403; adding the method to its own rule admits it.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/cors.html
    /// </summary>
    [Test]
    [DisplayName("s3.cors-preflight-for-a-method-only-another-origins-rule-allows-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-corsxrule-", Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "first draft\n" });
        await PutCorsRules(s3, bucket, Rules("GET"));
        var url = ObjectUrl(ctx, bucket, Key);

        // Each origin's own method passes, so the refusals below are about the rule, not the bucket.
        var (status, hdrs, body) = await AwaitStatus(ctx, url, Reader, "GET", "x-amz-meta-viewer", 200);
        Ensure(
            hdrs.GetValueOrDefault("access-control-allow-origin") == Reader,
            $"reader GET preflight answered {status} with Allow-Origin {Py.Repr(hdrs.GetValueOrDefault("access-control-allow-origin"))}: {Head(body)}");
        (status, hdrs, body) = await AwaitStatus(ctx, url, Editor, "DELETE", "x-amz-meta-editor", 200);
        Ensure(
            hdrs.GetValueOrDefault("access-control-allow-origin") == Editor,
            $"editor DELETE preflight answered {status} with Allow-Origin {Py.Repr(hdrs.GetValueOrDefault("access-control-allow-origin"))}: {Head(body)}");

        // The reader asks for DELETE, which only the editor's rule lists.
        (status, hdrs, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(Reader, "DELETE", "x-amz-meta-viewer"));
        Ensure(status == 403, $"reader DELETE preflight answered {status}, expected 403: {Head(body, 300)}");
        Ensure(
            XmlError(body) == ("AccessForbidden", CorsRequestNotAllowed, "DELETE", "OBJECT"),
            $"reader DELETE preflight refusal was {Repr(XmlError(body))}");
        var granted = Cors(hdrs).Keys.ToList();
        Ensure(granted.Count == 0, $"the refused reader DELETE preflight still carried {Py.Repr(granted)}");

        // The reader asks for its own method with the header only the editor's rule lists.
        (status, hdrs, body) = await S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(Reader, "GET", "x-amz-meta-editor"));
        Ensure(status == 403, $"reader preflight with the editor header answered {status}: {Head(body, 300)}");
        Ensure(
            XmlError(body) == ("AccessForbidden", CorsRequestNotAllowed, "GET", "OBJECT"),
            $"reader preflight with the editor header was refused as {Repr(XmlError(body))}");

        // Effect absent: the refused preflights left the stored rules as they were.
        var stored = await StoredCorsRules(s3, bucket);
        var readerMethods = stored.Where(r => r.AllowedOrigins.SequenceEqual([Reader])).Select(r => r.AllowedMethods).ToList();
        Ensure(
            readerMethods.Count == 1 && readerMethods[0].SequenceEqual(["GET"]),
            $"the reader rule's methods read back as {Py.Repr(readerMethods)}");

        // Restore: once the reader's own rule lists DELETE, the identical preflight is admitted.
        await PutCorsRules(s3, bucket, Rules("GET", "DELETE"));
        (status, hdrs, _) = await AwaitStatus(ctx, url, Reader, "DELETE", "x-amz-meta-viewer", 200);
        Ensure(
            (hdrs.GetValueOrDefault("access-control-allow-origin"), hdrs.GetValueOrDefault("access-control-allow-methods")) == (Reader, "GET, DELETE"),
            $"reader DELETE preflight after the rule change answered {status} with {Py.Repr(Cors(hdrs))}");
    }

    private static CORSRule[] Rules(params string[] readerMethods) =>
    [
        new CORSRule { AllowedOrigins = [Reader], AllowedMethods = [.. readerMethods], AllowedHeaders = ["x-amz-meta-viewer"] },
        new CORSRule { AllowedOrigins = [Editor], AllowedMethods = ["PUT", "DELETE"], AllowedHeaders = ["x-amz-meta-editor"] },
    ];

    /// <summary>
    /// <c>_await_status</c>: preflights until the answer is <paramref name="want"/>, for at most 45 s
    /// (and at most a fifth of the time left, but 5 s at least).
    /// </summary>
    private static Task<(int Status, Dictionary<string, string> Headers, byte[] Body)> AwaitStatus(
        FidelityContext ctx, string url, string origin, string method, string header, int want)
    {
        var budget = Math.Min(45.0, Math.Max(5.0, ctx.TimeLeftSeconds / 5));
        return PollUntil(
            () => S3Fidelity.Http(ctx, "OPTIONS", url, PreflightAsking(origin, method, header)),
            answer => answer.Status == want,
            TimeSpan.FromSeconds(budget),
            TimeSpan.FromSeconds(2),
            last => $"{origin} {method} preflight kept answering {last.Status}, not {want}: {Head(last.Body, 300)}");
    }
}
