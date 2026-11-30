// Translated from behavioral/s3/check_s3_website_hosting_index_only_config_round_trips_with_every_other_member_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-index-only-config-round-trips-with-every-other-member-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingIndexOnlyConfigRoundTripsWithEveryOtherMemberAbsent
{
    private const string Check = "s3-website-hosting-index-only-config-round-trips-with-every-other-member-absent";

    /// <summary>
    /// An index-only website document reads back with no ErrorDocument, redirect or routing rules.
    ///
    /// Wire's subset-semantics diff lets extra keys pass, so only an exact-keys assertion catches
    /// an emulator that invents an empty RoutingRules list or a default ErrorDocument.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-index-only-config-round-trips-with-every-other-member-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);
        await PutWebsite(s3, bucket, IndexOnlyWebsite());

        var got = await Website(s3, bucket);
        var index = got.GetValueOrDefault("IndexDocument");
        Ensure(Py.Equal(index, Dict(("Suffix", "index.html"))), $"IndexDocument must read back as {{'Suffix': 'index.html'}}; got {Py.Repr(index)}");
        var extra = got.Keys.Where(k => k != "IndexDocument").Order(StringComparer.Ordinal).ToList();
        Ensure(
            extra.Count == 0,
            $"no member other than IndexDocument was set, so none may be reported; got extra keys {Py.Repr(extra)} in {Py.Repr(got)}");
    }
}
