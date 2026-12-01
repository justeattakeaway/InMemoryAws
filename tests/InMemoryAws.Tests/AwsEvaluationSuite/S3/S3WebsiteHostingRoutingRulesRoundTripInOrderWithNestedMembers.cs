// Translated from behavioral/s3/check_s3_website_hosting_routing_rules_round_trip_in_order_with_nested_members.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-routing-rules-round-trip-in-order-with-nested-members</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingRoutingRulesRoundTripInOrderWithNestedMembers
{
    private const string Check = "s3-website-hosting-routing-rules-round-trip-in-order-with-nested-members";

    /// <summary>
    /// Routing rules read back in declared order, each Condition and Redirect intact and unpadded.
    ///
    /// A rule with only a prefix condition must gain no error-code condition, and a redirect with no
    /// HostName must not be given one.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-routing-rules-round-trip-in-order-with-nested-members")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);
        var rules = new List<object?>
        {
            Dict(("Condition", Dict(("KeyPrefixEquals", "docs/"))), ("Redirect", Dict(("ReplaceKeyPrefixWith", "documents/")))),
            Dict(
                ("Condition", Dict(("HttpErrorCodeReturnedEquals", "404"))),
                ("Redirect", Dict(("HostName", "example.com"), ("Protocol", "https"), ("HttpRedirectCode", "302"), ("ReplaceKeyWith", "not-found.html")))),
            Dict(("Redirect", Dict(("ReplaceKeyPrefixWith", "fallback/")))),
        };
        await PutWebsite(s3, bucket, Dict(("IndexDocument", Dict(("Suffix", "index.html"))), ("RoutingRules", rules)));

        var got = await Website(s3, bucket);
        var stored = got.GetValueOrDefault("RoutingRules") as List<object?> ?? [];
        Ensure(stored.Count == 3, $"three routing rules were written; {stored.Count} read back: {Py.Repr(stored)}");
        Ensure(
            Py.Equal(stored, rules),
            $"the routing rules must read back in declared order with every nested member as written and none added; wrote {Py.Repr(rules)}, read {Py.Repr(stored)}");
        var index = got.GetValueOrDefault("IndexDocument");
        Ensure(Py.Equal(index, Dict(("Suffix", "index.html"))), $"the index suffix must survive beside the rules; got {Py.Repr(index)}");
    }
}
