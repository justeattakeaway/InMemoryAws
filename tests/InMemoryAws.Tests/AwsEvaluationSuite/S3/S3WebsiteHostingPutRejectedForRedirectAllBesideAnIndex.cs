// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_for_redirect_all_beside_an_index.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-for-redirect-all-beside-an-index</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedForRedirectAllBesideAnIndex
{
    private const string Expected = "RedirectAllRequestsTo cannot be provided in conjunction with other Routing Rules.";

    /// <summary>
    /// RedirectAllRequestsTo cannot be combined with an IndexDocument: InvalidArgument, and the
    /// previously stored configuration survives the refusal.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-for-redirect-all-beside-an-index")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", null);

        // Positive control: a valid configuration on the same bucket is accepted and reads back.
        var before = await WebsiteControl(s3, bucket);

        var bad = Dict(("IndexDocument", Dict(("Suffix", "index.html"))), ("RedirectAllRequestsTo", Dict(("HostName", "example.com"))));
        var got = await ErrorPair(() => PutWebsite(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(got == ("InvalidArgument", Expected), $"PutBucketWebsite with both RedirectAllRequestsTo and an IndexDocument must be refused with {Repr(("InvalidArgument", Expected))}; got {Repr(got)} for {Py.Repr(bad)}");

        await EnsureWebsiteUnchanged(s3, bucket, before);
    }
}
