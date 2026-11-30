// Translated from behavioral/s3/check_s3_lifecycle_tag_omitted_rule_id_is_generated_unique_and_stable.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-omitted-rule-id-is-generated-unique-and-stable</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagOmittedRuleIdIsGeneratedUniqueAndStable
{
    /// <summary>
    /// Rules put without IDs read back with generated ones: non-empty, distinct, and stable. A second
    /// read returns the same IDs, and the generated ID leaves the filter unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-omitted-rule-id-is-generated-unique-and-stable")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        await PutRules(s3, bucket, Expiring(null, TagFilter(ShouldDelete()), 2), Expiring(null, PrefixFilter("logs/"), 3));

        var body = await Poll(() => Read(s3, bucket), b => RulesOf(b).Count == 2, "both id-less rules are readable");
        var byDays = RulesOf(body).ToDictionary(r => (int)((Dictionary<string, object?>)r["Expiration"]!)["Days"]!);
        Ensure(byDays.Keys.Order().SequenceEqual([2, 3]), $"both rules must read back; got {Py.Repr(RulesOf(body))}");
        var ids = new List<string?> { (string?)byDays[2].GetValueOrDefault("ID"), (string?)byDays[3].GetValueOrDefault("ID") };
        Ensure(ids.All(i => !string.IsNullOrEmpty(i)), $"every rule must read back with a non-empty generated ID; got {Py.Repr(ids)}");
        Ensure(ids[0] != ids[1], $"two id-less rules must receive distinct IDs; both got {Py.Repr(ids[0])}");
        var wantFilter = S3Fidelity.Boto(TagFilter(ShouldDelete()));
        Ensure(Py.Equal(byDays[2]["Filter"], wantFilter), $"the generated ID must not disturb the filter; read {Py.Repr(byDays[2])}");

        var again = await Read(s3, bucket);
        var againIds = RulesOf(again).Select(r => (string?)r.GetValueOrDefault("ID")).Order(StringComparer.Ordinal).ToList();
        var sortedIds = ids.Order(StringComparer.Ordinal).ToList();
        Ensure(
            againIds.SequenceEqual(sortedIds),
            $"a generated ID must be stored, not re-minted per read: first read {Py.Repr(sortedIds)}, second "
            + $"read {Py.Repr(againIds)}");
    }
}
