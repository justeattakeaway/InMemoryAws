// Translated from behavioral/s3/check_s3_lcp_omitted_rule_ids_are_generated_distinct_and_stable.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-omitted-rule-ids-are-generated-distinct-and-stable</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpOmittedRuleIdsAreGeneratedDistinctAndStable
{
    /// <summary>
    /// A rule sent without an ID gets one: non-empty, at most 255 chars, distinct, and stable. The
    /// caller-supplied ID is kept, rule order is preserved, and a second read returns the same IDs.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-omitted-rule-ids-are-generated-distinct-and-stable")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);
        LifecycleRule[] rules =
        [
            S3LcpFidelity.Expiring(null, "a/", 10),
            S3LcpFidelity.Expiring("named", "b/", 20),
            S3LcpFidelity.Expiring(null, "c/", 30),
            S3LcpFidelity.Expiring(null, "d/", 40),
        ];
        await S3Fidelity.PutLifecycle(s3, bucket, rules);
        var first = await S3LcpFidelity.SettledLifecycle(
            s3, bucket, r => S3LcpFidelity.IsConfig(r) && S3LcpFidelity.Rules(r).Count == rules.Length, $"the four-rule configuration on {bucket}");
        var ids = S3LcpFidelity.RuleIds(first);
        Ensure(ids.Count == rules.Length, $"expected {rules.Length} rule ids, got {Py.Repr(ids)}");
        Ensure(ids[1] == "named", $"the caller-supplied ID came back as {Py.Repr(ids[1])}, expected 'named'");
        foreach (var i in new[] { 0, 2, 3 })
        {
            Ensure(ids[i] is { Length: > 0 and <= 255 }, $"rule {i} was sent without an ID and reads back with ID {Py.Repr(ids[i])}; S3 must mint one");
        }

        Ensure(ids.Distinct().Count() == ids.Count, $"the rule IDs are not distinct: {Py.Repr(ids)}");
        List<object?> prefixes = [.. S3LcpFidelity.Rules(first).Select(r => ((Dictionary<string, object?>)r["Filter"]!)["Prefix"])];
        Ensure(Py.Equal(prefixes, new List<object?> { "a/", "b/", "c/", "d/" }), $"the rules read back in order {Py.Repr(prefixes)}");
        var second = await S3LcpFidelity.SettledLifecycle(s3, bucket, S3LcpFidelity.IsConfig, $"a second read of {bucket}", streak: 3);
        Ensure(S3LcpFidelity.RuleIds(second).SequenceEqual(ids), $"the minted IDs changed between reads: {Py.Repr(ids)} then {Py.Repr(S3LcpFidelity.RuleIds(second))}");
    }
}
