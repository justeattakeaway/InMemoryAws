// Translated from behavioral/s3/check_s3_website_hosting_error_document_round_trips_beside_the_index.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-error-document-round-trips-beside-the-index</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingErrorDocumentRoundTripsBesideTheIndex
{
    private const string Check = "s3-website-hosting-error-document-round-trips-beside-the-index";

    /// <summary>
    /// An ErrorDocument key round-trips beside the index suffix, each in its own nested map,
    /// with no other member present.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-error-document-round-trips-beside-the-index")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);
        var cfg = Dict(("IndexDocument", Dict(("Suffix", "home.htm"))), ("ErrorDocument", Dict(("Key", "errors/404.html"))));
        await PutWebsite(s3, bucket, cfg);

        var got = await Website(s3, bucket);
        Ensure(Py.Equal(got, cfg), $"the website document must read back exactly as written, {Py.Repr(cfg)}; got {Py.Repr(got)}");
    }
}
