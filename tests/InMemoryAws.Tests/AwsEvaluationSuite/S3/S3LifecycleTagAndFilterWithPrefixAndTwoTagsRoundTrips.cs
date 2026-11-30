// Translated from behavioral/s3/check_s3_lifecycle_tag_and_filter_with_prefix_and_two_tags_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-and-filter-with-prefix-and-two-tags-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagAndFilterWithPrefixAndTwoTagsRoundTrips
{
    /// <summary>
    /// <c>And{Prefix, Tags[2]}</c> keeps both tags in order beside Prefix; <c>And{Tags[2]}</c> comes
    /// back with NO Prefix key rather than one filled in as "".
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-and-filter-with-prefix-and-two-tags-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        var withPrefix = Expiring("and-prefix", AndFilter("archive/", ShouldDelete(), S3Fidelity.LifecycleTag("team", "orders")), 3);
        var noPrefix = Expiring("and-tags", AndFilter(null, S3Fidelity.LifecycleTag("team", "orders"), ShouldDelete()), 5);
        await PutRules(s3, bucket, withPrefix, noPrefix);

        var stored = (await AwaitRules(s3, bucket, ["and-prefix", "and-tags"], "both And rules are readable"))
            .ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);
        Ensure(stored.Count == 2, $"two rules were put; read back {Py.Repr(stored.Keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            Py.Equal(stored["and-prefix"], S3Fidelity.Boto(withPrefix)),
            $"And{{Prefix, Tags}} must read back unchanged, tags in declared order; wrote {Py.Repr(S3Fidelity.Boto(withPrefix))}, "
            + $"read {Py.Repr(stored["and-prefix"])}");
        Ensure(
            Py.Equal(stored["and-tags"]["Filter"], S3Fidelity.Boto(noPrefix.Filter)),
            "an And with no Prefix must read back with NO Prefix key and its tags in declared order; "
            + $"read {Py.Repr(stored["and-tags"]["Filter"])}");
        Ensure(
            Py.Equal(stored["and-tags"], S3Fidelity.Boto(noPrefix)),
            $"the prefix-less And rule must otherwise round-trip unchanged; read {Py.Repr(stored["and-tags"])}");
    }
}
