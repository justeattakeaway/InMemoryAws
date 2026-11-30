// Translated from behavioral/s3/check_s3_lcp_cdk_six_rule_configuration_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-cdk-six-rule-configuration-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpCdkSixRuleConfigurationRoundTrips
{
    /// <summary>
    /// A six-rule CDK-shaped lifecycle configuration reads back rule for rule, in declaration order.
    /// Each rule's filter shape (empty or Prefix) and its own action stay bound to it across all six
    /// rules, with no rule gaining an action or filter it was not given.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-cdk-six-rule-configuration-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, versioned: true);
        var cdkRules = S3LcpFidelity.CdkRules();
        var resp = await S3Fidelity.PutLifecycle(s3, bucket, cdkRules);
        Ensure(
            resp.TransitionDefaultMinimumObjectSize?.Value == "all_storage_classes_128K",
            $"PUT answered TransitionDefaultMinimumObjectSize={Py.Repr(resp.TransitionDefaultMinimumObjectSize?.Value)}, "
            + "expected the documented default 'all_storage_classes_128K'");

        var read = await S3LcpFidelity.SettledLifecycle(
            s3, bucket, r => S3LcpFidelity.IsConfig(r) && S3LcpFidelity.Rules(r).Count == cdkRules.Length, $"the six-rule configuration on {bucket}");
        var rules = S3LcpFidelity.Rules(read);
        Ensure(rules.Count == cdkRules.Length, $"expected {cdkRules.Length} rules, got {Py.Repr(rules)}");
        for (var i = 0; i < cdkRules.Length; i++)
        {
            var sent = S3Fidelity.Boto(cdkRules[i]);
            var withoutId = rules[i].Where(kv => kv.Key != "ID").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            Ensure(
                Py.Equal(withoutId, sent),
                $"rule {i} reads back as {Py.Repr(withoutId)}, declared {Py.Repr(sent)} -- an action moved, a filter "
                + "changed shape, or a key was filled in that was never sent");
        }

        var size = ((Dictionary<string, object?>)read!).GetValueOrDefault("TransitionDefaultMinimumObjectSize");
        Ensure(Equals(size, "all_storage_classes_128K"), $"GET reports TransitionDefaultMinimumObjectSize={Py.Repr(size)}");
    }
}
