// Translated from behavioral/s3/check_s3_lcp_rule_and_filter_prefix_together_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-rule-and-filter-prefix-together-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpRuleAndFilterPrefixTogetherRejected
{
    /// <summary>
    /// A rule carrying BOTH the legacy top-level Prefix and a Filter is refused MalformedXML: the two
    /// forms are mutually exclusive, and the bucket's existing configuration survives the refusal.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-rule-and-filter-prefix-together-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3LcpFidelity.KeepControl()]);

#pragma warning disable CS0618 // The legacy rule-level Prefix is the point of the check.
        var bad = new LifecycleRule
        {
            Id = "both",
            Status = LifecycleRuleStatus.Enabled,
            Prefix = "x/",
            Filter = new LifecycleFilter { Prefix = "x/" },
            Expiration = new LifecycleRuleExpiration { Days = 3 },
        };
#pragma warning restore CS0618
        var (code, message) = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, bad));
        Ensure(
            (code, message) == S3Fidelity.SchemaRefusal,
            "Rule.Prefix and Rule.Filter cannot both be present: expected "
            + $"('MalformedXML', {Py.Repr(S3Fidelity.SchemaRefusalMessage)}), got {S3Fidelity.Repr((code, message))}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
