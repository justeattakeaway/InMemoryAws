// Translated from behavioral/s3/check_s3_website_hosting_redirect_all_requests_round_trips_without_inventing_a_protocol.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-redirect-all-requests-round-trips-without-inventing-a-protocol</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingRedirectAllRequestsRoundTripsWithoutInventingAProtocol
{
    private const string Check = "s3-website-hosting-redirect-all-requests-round-trips-without-inventing-a-protocol";

    /// <summary>
    /// A redirect-all website reads back with only its host name: no defaulted Protocol, no index.
    ///
    /// A declared Protocol then round-trips beside a new host name.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-redirect-all-requests-round-trips-without-inventing-a-protocol")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);
        await PutWebsite(s3, bucket, Dict(("RedirectAllRequestsTo", Dict(("HostName", "example.com")))));

        var got = await Website(s3, bucket);
        Ensure(
            Py.Equal(got, Dict(("RedirectAllRequestsTo", Dict(("HostName", "example.com"))))),
            $"a redirect-all document with no Protocol must read back with only HostName set and no other member; got {Py.Repr(got)}");

        var declared = Dict(("RedirectAllRequestsTo", Dict(("HostName", "example.org"), ("Protocol", "https"))));
        await PutWebsite(s3, bucket, declared);
        var got2 = await Website(s3, bucket);
        Ensure(Py.Equal(got2, declared), $"a declared Protocol must round-trip beside the new host; got {Py.Repr(got2)}");
    }
}
