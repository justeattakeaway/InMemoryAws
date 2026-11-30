// Translated from behavioral/s3/check_s3_website_hosting_put_replaces_rather_than_merges_the_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-replaces-rather-than-merges-the-configuration</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutReplacesRatherThanMergesTheConfiguration
{
    private const string Check = "s3-website-hosting-put-replaces-rather-than-merges-the-configuration";

    /// <summary>
    /// A second PutBucketWebsite replaces the whole document, member by member: one it omits
    /// disappears even where another it re-states survives, and a list it re-states is swapped
    /// wholesale rather than merged element-wise with the one it replaces.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-replaces-rather-than-merges-the-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);
        var first = Dict(
            ("IndexDocument", Dict(("Suffix", "index.html"))),
            ("ErrorDocument", Dict(("Key", "error.html"))),
            ("RoutingRules", new List<object?>
            {
                Dict(("Condition", Dict(("KeyPrefixEquals", "old/"))), ("Redirect", Dict(("ReplaceKeyPrefixWith", "moved/")))),
            }));
        await PutWebsite(s3, bucket, first);
        var got1 = await Website(s3, bucket);
        Ensure(Py.Equal(got1, first), $"the first document must read back as written; got {Py.Repr(got1)}");

        var second = Dict(
            ("IndexDocument", Dict(("Suffix", "default.html"))),
            ("RoutingRules", new List<object?>
            {
                Dict(("Condition", Dict(("KeyPrefixEquals", "legacy/"))), ("Redirect", Dict(("ReplaceKeyPrefixWith", "archive/")))),
            }));
        await PutWebsite(s3, bucket, second);
        var got2 = await Website(s3, bucket);
        Ensure(
            Py.Equal(got2, second),
            "the second put must REPLACE the document — ErrorDocument gone even though RoutingRules " +
            "was re-stated, and RoutingRules holding only the second put's rule rather than both; " +
            $"got {Py.Repr(got2)}");
    }
}
