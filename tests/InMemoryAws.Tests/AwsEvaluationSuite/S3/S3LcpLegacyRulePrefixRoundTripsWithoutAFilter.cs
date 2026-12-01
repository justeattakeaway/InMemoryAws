// Translated from behavioral/s3/check_s3_lcp_legacy_rule_prefix_round_trips_without_a_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-legacy-rule-prefix-round-trips-without-a-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpLegacyRulePrefixRoundTripsWithoutAFilter
{
    private const string Check = "s3-lcp-legacy-rule-prefix-round-trips-without-a-filter";

    /// <summary>
    /// A rule declared with the legacy top-level Prefix reads back Prefix-kept, no Filter invented (and
    /// the reverse for a modern Filter.Prefix rule), and each GET body is itself valid PUT input that
    /// reproduces the identical document: GET is not rendering one shape while storing another.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-legacy-rule-prefix-round-trips-without-a-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, Check);

#pragma warning disable CS0618 // The legacy rule-level Prefix is the point of the check.
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule { Id = "legacy", Status = LifecycleRuleStatus.Enabled, Prefix = "logs/", Expiration = new LifecycleRuleExpiration { Days = 3 } });
#pragma warning restore CS0618
        var read = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["legacy"]), $"the legacy-prefix rule on {bucket}");
        var rule = S3LcpFidelity.Rules(read)[0];
        Ensure(Equals(rule.GetValueOrDefault("Prefix"), "logs/"), $"the legacy rule reads back as {Py.Repr(rule)}, Prefix lost");
        Ensure(!rule.ContainsKey("Filter"), $"the legacy rule grew a Filter it was never sent: {Py.Repr(rule)}");

        // Echo: the exact body GET just returned is itself valid PUT input, and PUTting it back
        // unchanged reproduces the identical document.
        await S3Fidelity.PutLifecycle(s3, bucket, FromBoto(rule));
        var echoed = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["legacy"]), $"the echoed legacy-prefix rule on {bucket}");
        Ensure(
            Py.Equal(S3LcpFidelity.Rules(echoed)[0], rule),
            $"PUTting the legacy rule's own GET body back changed it: sent {Py.Repr(rule)}, read back {Py.Repr(S3LcpFidelity.Rules(echoed)[0])}");

        await S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring("modern", "logs/", 3));
        read = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["modern"]), $"the filter-scoped rule on {bucket}");
        rule = S3LcpFidelity.Rules(read)[0];
        Ensure(Py.Equal(rule.GetValueOrDefault("Filter"), new Dictionary<string, object?> { ["Prefix"] = "logs/" }), $"the modern rule reads back as {Py.Repr(rule)}");
        Ensure(!rule.ContainsKey("Prefix"), $"the modern rule grew a top-level Prefix: {Py.Repr(rule)}");
        await S3Fidelity.PutLifecycle(s3, bucket, FromBoto(rule));
        echoed = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["modern"]), $"the echoed filter-scoped rule on {bucket}");
        Ensure(
            Py.Equal(S3LcpFidelity.Rules(echoed)[0], rule),
            $"PUTting the modern rule's own GET body back changed it: sent {Py.Repr(rule)}, read back {Py.Repr(S3LcpFidelity.Rules(echoed)[0])}");
    }

    /// <summary>
    /// The rule boto3 sends for <c>{"Rules": [rule]}</c>, from the dict GET returned (the members these
    /// rules have: ID, Status, a legacy Prefix or a Filter's Prefix, and Expiration.Days).
    /// </summary>
    private static LifecycleRule FromBoto(Dictionary<string, object?> rule)
    {
        var sent = new LifecycleRule
        {
            Id = (string?)rule.GetValueOrDefault("ID"),
            Status = new LifecycleRuleStatus((string)rule["Status"]!),
            Expiration = new LifecycleRuleExpiration { Days = (int)((Dictionary<string, object?>)rule["Expiration"]!)["Days"]! },
        };
#pragma warning disable CS0618 // The legacy rule-level Prefix is the point of the check.
        if (rule.GetValueOrDefault("Prefix") is string prefix)
        {
            sent.Prefix = prefix;
        }
#pragma warning restore CS0618

        if (rule.GetValueOrDefault("Filter") is Dictionary<string, object?> filter)
        {
            sent.Filter = new LifecycleFilter { Prefix = (string?)filter.GetValueOrDefault("Prefix") };
        }

        return sent;
    }
}
