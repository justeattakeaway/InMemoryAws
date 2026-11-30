// Translated from behavioral/s3/check_s3_lifecycle_tag_single_tag_filter_round_trips_as_filter_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-single-tag-filter-round-trips-as-filter-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagSingleTagFilterRoundTripsAsFilterTag
{
    /// <summary>
    /// A one-tag lifecycle rule put through the API reads back as Filter.Tag, and nothing else is
    /// added: not rewritten into And, not given an empty Prefix, and no action the caller did not declare.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-single-tag-filter-round-trips-as-filter-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        var rule = Expiring("expire-tagged", TagFilter(ShouldDelete()), 1);
        await PutRules(s3, bucket, rule);

        var stored = await AwaitRules(s3, bucket, ["expire-tagged"], "the one-tag rule is readable");
        Ensure(stored.Count == 1, $"exactly one rule was put; the bucket reads back {Py.Repr(stored)}");
        var wrote = S3Fidelity.Boto(rule);
        Ensure(
            Py.Equal(stored[0], wrote),
            "the rule must read back key-for-key as written — Filter.Tag stays Filter.Tag, no action is "
            + $"added and no field is dropped; wrote {Py.Repr(wrote)}, read {Py.Repr(stored[0])}");
        var filter = (Dictionary<string, object?>)stored[0]["Filter"]!;
        Ensure(
            !filter.ContainsKey("And") && !filter.ContainsKey("Prefix"),
            $"a single declared tag must not be normalised into And or given a Prefix; got {Py.Repr(filter)}");
    }
}
