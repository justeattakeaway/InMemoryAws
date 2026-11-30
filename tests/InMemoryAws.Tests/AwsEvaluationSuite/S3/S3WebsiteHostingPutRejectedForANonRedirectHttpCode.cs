// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_for_a_non_redirect_http_code.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-for-a-non-redirect-http-code</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedForANonRedirectHttpCode
{
    private const string Check = "s3-website-hosting-put-rejected-for-a-non-redirect-http-code";
    private const string RedirectCode = "200";
    private const string Expected = "The provided HTTP redirect code (200) is not valid. Valid codes are 3XX except 300.";

    /// <summary>
    /// A routing rule whose HttpRedirectCode is not a 3XX code is InvalidRequest.
    ///
    /// HttpRedirectCode is a free string in the model, so '200' is well-formed on the wire; the
    /// refusal must also leave the earlier configuration stored.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-for-a-non-redirect-http-code")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);

        // Positive control: a valid configuration on the same bucket is accepted and reads back.
        var before = await WebsiteControl(s3, bucket);

        var bad = Dict(("IndexDocument", Dict(("Suffix", "index.html"))), ("RoutingRules", new List<object?> { Dict(("Redirect", Dict(("HttpRedirectCode", RedirectCode), ("ReplaceKeyPrefixWith", "moved/")))) }));
        var error = await ErrorPair(() => PutWebsite(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(error.Code == "InvalidRequest", $"PutBucketWebsite with HttpRedirectCode {Py.Repr(RedirectCode)} must be refused with InvalidRequest; got {ErrorDictRepr(error)} for {Py.Repr(bad)}");
        Ensure(error.Message == Expected, $"expected the message {Py.Repr(Expected)}, got {Py.Repr(error.Message)}");

        await EnsureWebsiteUnchanged(s3, bucket, before);
    }
}
