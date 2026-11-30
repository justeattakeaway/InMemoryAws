// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_for_fifty_one_routing_rules.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-for-fifty-one-routing-rules</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedForFiftyOneRoutingRules
{
    /// <summary>
    /// Fifty routing rules are stored in order; a fifty-first is InvalidRequest and changes nothing.
    ///
    /// The limit of 50 is not in the model, so the boundary is only meaningful beside its control.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-for-fifty-one-routing-rules")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", null);
        var rules = PrefixRoutingRules(51);
        var fifty = rules.Take(50).ToList();

        await PutWebsite(s3, bucket, Dict(("IndexDocument", Dict(("Suffix", "index.html"))), ("RoutingRules", fifty)));
        var stored = StoredRules(await Website(s3, bucket));
        Ensure(stored.Count == 50, $"the 50-rule control must store 50 rules; it stored {stored.Count}");
        Ensure(
            Py.Equal(stored, fifty),
            "the 50 rules must read back in declared order and unaltered; first mismatch at " +
            $"{Py.Repr(FirstMismatch(stored, rules))}");

        var error = await ErrorPair(
            () => PutWebsite(s3, bucket, Dict(("IndexDocument", Dict(("Suffix", "index.html"))), ("RoutingRules", rules))),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(error.Code == "InvalidRequest", $"51 routing rules must be refused with InvalidRequest; got {ErrorDictRepr(error)}");
        const string expectedMessage = "51 routing rules provided, the number of routing rules in a website configuration is limited to 50.";
        Ensure(error.Message == expectedMessage, $"expected the message {Py.Repr(expectedMessage)}, got {Py.Repr(error.Message)}");

        var after = StoredRules(await Website(s3, bucket));
        Ensure(Py.Equal(after, fifty), $"the refused 51-rule put must leave the 50 stored rules in place; {after.Count} rules remain");
    }

    /// <summary><c>_website(s3, bucket).get("RoutingRules") or []</c>.</summary>
    private static List<object?> StoredRules(Dictionary<string, object?> website) =>
        website.GetValueOrDefault("RoutingRules") as List<object?> ?? [];

    private static int? FirstMismatch(List<object?> stored, List<object?> rules)
    {
        for (var i = 0; i < Math.Min(stored.Count, rules.Count); i++)
        {
            if (!Py.Equal(stored[i], rules[i]))
            {
                return i;
            }
        }

        return null;
    }
}
