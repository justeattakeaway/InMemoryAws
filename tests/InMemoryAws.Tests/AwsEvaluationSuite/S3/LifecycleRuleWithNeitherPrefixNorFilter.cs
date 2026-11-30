// Translated from behavioral/s3/check_lifecycle_rule_with_neither_prefix_nor_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-rule-with-neither-prefix-nor-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleRuleWithNeitherPrefixNorFilter
{
    /// <summary>
    /// A lifecycle rule carrying neither a Filter nor a Prefix is refused as MalformedXML and the
    /// stored configuration is untouched; the same rule with an empty Prefix is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-rule-with-neither-prefix-nor-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lcnone-");

        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "keep-staging",
            Filter = new LifecycleFilter { Prefix = "staging/" },
            Status = LifecycleRuleStatus.Enabled,
            Expiration = new LifecycleRuleExpiration { Days = 45 },
        });
        var stored = await RulesOnceSettled(ctx, s3, bucket, ["keep-staging"]);
        var staging = new Dictionary<string, object?> { ["Prefix"] = "staging/" };
        Ensure(Py.Equal(stored[0].GetValueOrDefault("Filter"), staging), $"the control rule's filter read back as {Py.Repr(stored[0].GetValueOrDefault("Filter"))}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Bare()), "expected a refusal, but the call succeeded");
        Ensure(got == S3Fidelity.SchemaRefusal, $"a rule with neither Filter nor Prefix answered {S3Fidelity.Repr(got)}");

        var after = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var summary = after.Select(r => (object?)(r["ID"], r.GetValueOrDefault("Filter"), ((Dictionary<string, object?>)r["Expiration"]!).GetValueOrDefault("Days"))).ToList();
        var wantSummary = new List<object?> { ("keep-staging", staging, 45) };
        Ensure(Py.Equal(summary, wantSummary), $"the refused put changed the stored rules to {Py.Repr(after)}");

        var scoped = Bare();
        scoped.Prefix = string.Empty;
        await S3Fidelity.PutLifecycle(s3, bucket, scoped);
        var replaced = await RulesOnceSettled(ctx, s3, bucket, ["unscoped"]);
        Ensure(Equals(replaced[0].GetValueOrDefault("Prefix"), string.Empty) && !replaced[0].ContainsKey("Filter"), $"the rule with an empty Prefix read back as {Py.Repr(replaced[0])}");
        Ensure(
            Py.Equal(((Dictionary<string, object?>)replaced[0]["Expiration"]!).GetValueOrDefault("Days"), 30),
            $"the accepted rule's expiration read back as {Py.Repr(replaced[0]["Expiration"])}");
    }

    private static LifecycleRule Bare() => new()
    {
        Id = "unscoped",
        Status = LifecycleRuleStatus.Enabled,
        Expiration = new LifecycleRuleExpiration { Days = 30 },
    };

    /// <summary><c>_rules_once_settled</c>: the bucket's lifecycle rules, polled until their IDs are <paramref name="wantIds"/>.</summary>
    private static async Task<List<Dictionary<string, object?>>> RulesOnceSettled(FidelityContext ctx, IAmazonS3 s3, string bucket, string[] wantIds)
    {
        var budget = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60));
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Ids(r).SequenceEqual(wantIds), budget);
        Ensure(Ids(read).SequenceEqual(wantIds), $"lifecycle rule IDs never became {Py.Repr(wantIds)}; last read {Py.Repr(read is List<Dictionary<string, object?>> ? Ids(read) : read)}");
        return (List<Dictionary<string, object?>>)read!;

        static List<string> Ids(object? read) => read is List<Dictionary<string, object?>> rules ? [.. rules.Select(r => (string)r["ID"]!)] : [];
    }
}
