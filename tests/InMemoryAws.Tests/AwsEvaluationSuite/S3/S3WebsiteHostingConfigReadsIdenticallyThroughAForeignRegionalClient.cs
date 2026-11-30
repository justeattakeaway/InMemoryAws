// Translated from behavioral/s3/check_s3_website_hosting_config_reads_identically_through_a_foreign_regional_client.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-config-reads-identically-through-a-foreign-regional-client</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingConfigReadsIdenticallyThroughAForeignRegionalClient
{
    private const string Check = "s3-website-hosting-config-reads-identically-through-a-foreign-regional-client";

    /// <summary>
    /// A website document reads back identically through a client configured for another region.
    ///
    /// Bucket sub-resources are bucket-scoped: an emulator that keys sub-resource state by the
    /// request's region returns a different document, or none, through the second client.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-config-reads-identically-through-a-foreign-regional-client")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);
        var cfg = Dict(("IndexDocument", Dict(("Suffix", "index.html"))), ("ErrorDocument", Dict(("Key", "error.html"))));
        await PutWebsite(s3, bucket, cfg);

        // Any second commercial region works; the pair only avoids picking the region itself.
        var other = ctx.Region != "us-east-2" ? "us-east-2" : "us-west-2";
        var home = await Website(s3, bucket);
        var away = await Website(ctx.S3Client(other), bucket);
        Ensure(Py.Equal(home, cfg), $"the home-region read must return the stored document; got {Py.Repr(home)}");
        Ensure(
            Py.Equal(away, home),
            $"the read through a {Py.Repr(other)} client must equal the home-region read; home {Py.Repr(home)}, away {Py.Repr(away)}");
    }
}
