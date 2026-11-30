// Translated from behavioral/s3/check_s3_lcp_disabled_only_configuration_still_reads_back.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-disabled-only-configuration-still-reads-back</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpDisabledOnlyConfigurationStillReadsBack
{
    /// <summary>
    /// A configuration whose only rule is Disabled still answers GET, not NoSuchLifecycleConfiguration.
    /// An emulator that drops disabled-only rules, or infers "no policy" from an inactive rule, flips
    /// that answer though the wire body looks identical either way.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-disabled-only-configuration-still-reads-back")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);
        await S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring("paused", null, 3, "Disabled"));
        var read = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["paused"]), $"the disabled-only configuration on {bucket}");
        var rule = S3LcpFidelity.Rules(read)[0];
        Ensure(Equals(rule["Status"], "Disabled"), $"the paused rule reads back with Status {Py.Repr(rule["Status"])}");
        Ensure(
            Py.Equal(rule.GetValueOrDefault("Expiration"), new Dictionary<string, object?> { ["Days"] = 3 }),
            $"the paused rule's action is {Py.Repr(rule.GetValueOrDefault("Expiration"))}");
        Ensure(Py.Equal(rule.GetValueOrDefault("Filter"), new Dictionary<string, object?>()), $"the paused rule's filter is {Py.Repr(rule.GetValueOrDefault("Filter"))}");
    }
}
