// Translated from behavioral/s3/check_lifecycle_rule_prefix_over_1024_bytes_rejected_keeps_prior_rules.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-rule-prefix-over-1024-bytes-rejected-keeps-prior-rules</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleRulePrefixOver1024BytesRejectedKeepsPriorRules
{
    private const string Check = "lifecycle-rule-prefix-over-1024-bytes-rejected-keeps-prior-rules";

    // 342 characters each; the 'ß' is two UTF-8 bytes.
    private static readonly string AtBound = new string('ß', 341) + "logs/" + new string('q', 337);
    private static readonly string PastBound = new string('ß', 342) + "logs/" + new string('q', 336);
    private static readonly string LegacyAtBound = new string('ß', 341) + "arch/" + new string('q', 337);
    private static readonly (string?, string?) Refusal = ("InvalidRequest", "The maximum size of a prefix is 1024");

    /// <summary>
    /// A lifecycle rule prefix is bounded at 1024 UTF-8 bytes in both the Filter and the legacy
    /// rule-level Prefix, and a refused replacement leaves the bucket's stored rules untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-rule-prefix-over-1024-bytes-rejected-keeps-prior-rules")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-lcpx-");

        // A configuration of legacy rules alone: S3 refuses a rule-level Prefix beside Filter rules.
        await S3Fidelity.PutLifecycle(s3, bucket, Rule("legacy-edge", LegacyAtBound, 60, legacy: true));
        ctx.OnCleanup(() => s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket }));
        var legacyStored = new Dictionary<string, (string?, int)>(StringComparer.Ordinal) { ["legacy-edge"] = (LegacyAtBound, 60) };
        var seen = await RulesOnceEqual(ctx, s3, bucket, legacyStored);
        Ensure(
            Same(seen, legacyStored),
            $"the legacy rules read back with prefix byte lengths {Widths(seen)}, expected only legacy-edge (60 days, 1024-byte rule-level prefix)");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule("short", "tmp/", 7), Rule("edge", AtBound, 30));
        var stored = new Dictionary<string, (string?, int)>(StringComparer.Ordinal) { ["short"] = ("tmp/", 7), ["edge"] = (AtBound, 30) };
        var before = await RulesOnceEqual(ctx, s3, bucket, stored);
        Ensure(
            Same(before, stored),
            $"the replacing rules read back with prefix byte lengths {Widths(before)}, expected short (7 days) and edge (30 days, 1024-byte Filter prefix) in place of legacy-edge");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule("short", "tmp/", 1), Rule("over", PastBound, 2)), "the call was expected to be refused but succeeded");
        Ensure(got == Refusal, $"a 1025-byte filter prefix answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Refusal)}");

        got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule("legacy", PastBound, 3, legacy: true)), "the call was expected to be refused but succeeded");
        Ensure(got == Refusal, $"a 1025-byte rule-level prefix answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Refusal)}");

        var after = await Rules(s3, bucket);
        Ensure(Same(after, stored), $"after two refused replacements the rules are {Repr(after)}, expected the stored short (7 days) and edge (30 days) rules");
    }

    private static LifecycleRule Rule(string id, string prefix, int days, bool legacy = false)
    {
        var rule = new LifecycleRule { Id = id, Status = LifecycleRuleStatus.Enabled, Expiration = new LifecycleRuleExpiration { Days = days } };
        if (legacy)
        {
            rule.Prefix = prefix;
        }
        else
        {
            rule.Filter = new LifecycleFilter { Prefix = prefix };
        }

        return rule;
    }

    /// <summary><c>_rules</c>: each rule's ID to its (prefix, days), the prefix from the Filter or the rule.</summary>
    private static async Task<Dictionary<string, (string?, int)>> Rules(IAmazonS3 s3, string bucket)
    {
        var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        return rules.ToDictionary(
            r => (string)r["ID"]!,
            r => ((string?)((r.GetValueOrDefault("Filter") as Dictionary<string, object?>)?.GetValueOrDefault("Prefix") ?? r.GetValueOrDefault("Prefix")),
                (int)((Dictionary<string, object?>)r["Expiration"]!)["Days"]!),
            StringComparer.Ordinal);
    }

    /// <summary><c>_rules_once_equal</c>: reads the rules until they equal <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, (string?, int)>> RulesOnceEqual(FidelityContext ctx, IAmazonS3 s3, string bucket, Dictionary<string, (string?, int)> want)
    {
        var deadline = Math.Max(10.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (raw, _) = await S3Fidelity.LifecycleRules(s3, bucket);
            var seen = raw is null ? new Dictionary<string, (string?, int)>(StringComparer.Ordinal) : await Rules(s3, bucket);
            if (Same(seen, want) || clock.Elapsed.TotalSeconds > deadline)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    private static bool Same(Dictionary<string, (string?, int)> got, Dictionary<string, (string?, int)> want) =>
        got.Count == want.Count && got.All(e => want.TryGetValue(e.Key, out var w) && e.Value == w);

    private static string Widths(Dictionary<string, (string?, int)> rules) =>
        Py.Repr(rules.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => (e.Key, Encoding.UTF8.GetByteCount(e.Value.Item1 ?? string.Empty))).ToList());

    private static string Repr(Dictionary<string, (string?, int)> rules) =>
        Py.Repr(rules.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => (e.Key, e.Value)).ToList());
}
