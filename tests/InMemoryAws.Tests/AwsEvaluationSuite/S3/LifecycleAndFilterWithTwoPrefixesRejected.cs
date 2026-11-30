// Translated from behavioral/s3/check_lifecycle_and_filter_with_two_prefixes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-and-filter-with-two-prefixes-rejected</summary>
/// <remarks>
/// The check inserts a second Prefix into the serialized document in a botocore hook; the port sends
/// the document botocore serializes, with the second Prefix beside the first, through
/// <see cref="S3Fidelity.PutLifecycleDocument"/>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleAndFilterWithTwoPrefixesRejected
{
    private const string OnePrefix = "An And operator may only contain one 'Prefix'.";
    private const string First = "<Prefix>reports/</Prefix>";
    private const string Second = "<Prefix>archive/</Prefix>";

    /// <summary>
    /// A lifecycle And filter holds at most one Prefix: a document with two is refused InvalidRequest
    /// and the rule stored by the accepted one-prefix document stays in force.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-and-filter-with-two-prefixes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lcand-");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule("reports/"));
        var before = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var wantFilter = S3Fidelity.Boto(Rule("reports/"))["Filter"];
        Ensure(Py.Equal(before.Select(r => r["Filter"]).ToList(), new List<object?> { wantFilter }), $"the one-prefix And filter was stored as {Py.Repr(before.Select(r => r["Filter"]).ToList())}");

        // botocore's serialization of _rules("reports/"), with the second Prefix inserted beside the first.
        var body = $"<LifecycleConfiguration xmlns=\"{S3Fidelity.S3Namespace}\"><Rule><Expiration><Days>30</Days></Expiration><ID>scoped-expiry</ID>"
            + $"<Filter><And>{First}<Tag><Key>tier</Key><Value>cold</Value></Tag></And></Filter><Status>Enabled</Status></Rule></LifecycleConfiguration>";
        Ensure(body.Split(First).Length - 1 == 1, $"the serialized document holds {body.Split(First).Length - 1} prefixes");
        body = body.Replace(First, First + Second, StringComparison.Ordinal);
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycleDocument(ctx, bucket, body), "expected the configuration to be refused, but it succeeded");
        Ensure(got == ("InvalidRequest", OnePrefix), $"an And filter with two Prefix elements answered {S3Fidelity.Repr(got)}, expected ('InvalidRequest', {Py.Repr(OnePrefix)})");

        var after = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(Py.Equal(after, before), $"the refused document changed the stored rules from {Py.Repr(before)} to {Py.Repr(after)}");
    }

    private static LifecycleRule Rule(string prefix) => new()
    {
        Id = "scoped-expiry",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = prefix, Tags = [S3Fidelity.LifecycleTag("tier", "cold")] } },
        Expiration = new LifecycleRuleExpiration { Days = 30 },
    };
}
