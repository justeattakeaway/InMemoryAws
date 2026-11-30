// Translated from behavioral/s3__sqs/check_notification_suffix_only_rule_overlapping_prefix_only_rule_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.notification-suffix-only-rule-overlapping-prefix-only-rule-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationSuffixOnlyRuleOverlappingPrefixOnlyRuleRejected
{
    private const string Check = "notification-suffix-only-rule-overlapping-prefix-only-rule-rejected";
    private const string Ambiguous =
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.";

    /// <summary>
    /// A prefix-only rule matches any suffix and a suffix-only rule any prefix, so the two overlap on
    /// one event type and are refused; giving the suffix rule a disjoint prefix makes them coexist.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.notification-suffix-only-rule-overlapping-prefix-only-rule-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = FidelityContext.UniqueName("sim2real-sfxonly-");
        var (url, arn) = await S3NotificationRuleChecks.OwnedQueue(ctx, "sim2real-sfxonly-q-", bucket, Check);
        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);

        var reports = Rule("reports", arn, ("prefix", "reports/"));
        await S3NotificationRuleChecks.PutFirst(ctx, s3, bucket, [reports]);

        var csvAnywhere = Rule("csv", arn, ("suffix", ".csv"));
        var err = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [reports, csvAnywhere]),
            "the configuration was expected to be refused but was accepted");
        Ensure(
            err == ("InvalidArgument", Ambiguous),
            $"a suffix .csv rule beside a prefix reports/ rule answered {S3Fidelity.Repr(err)}, expected InvalidArgument with {Py.Repr(Ambiguous)}");
        var stored = await StoredFilters(s3, bucket);
        Ensure(
            Py.Equal(stored, new Dictionary<string, object?> { ["reports"] = Pairs(("Prefix", "reports/")) }),
            $"the refused put left the stored rules as {Py.Repr(stored)}");

        var csvExports = Rule("csv", arn, ("prefix", "exports/"), ("suffix", ".csv"));
        await S3Fidelity.PutQueueRules(s3, bucket, [reports, csvExports]);
        stored = await StoredFilters(s3, bucket);
        Ensure(
            Py.Equal(stored, new Dictionary<string, object?>
            {
                ["reports"] = Pairs(("Prefix", "reports/")),
                ["csv"] = Pairs(("Prefix", "exports/"), ("Suffix", ".csv")),
            }),
            $"the disjoint-prefix pair was stored as {Py.Repr(stored)}");

        const string reportCsv = "reports/q1.csv";
        const string exportCsv = "exports/q1.csv";
        foreach (var key in new[] { reportCsv, exportCsv })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "a,b\n1,2\n" });
        }

        string[] keys = [reportCsv, exportCsv];
        var seen = await S3NotificationRuleChecks.RecordsUntil(
            ctx, sqs, url,
            s => keys.All(k => s.Exists(r => r.Key == k)),
            s => $"no creation event for {Py.Repr(keys.Where(k => !s.Exists(r => r.Key == k)).Order(StringComparer.Ordinal).ToList())}; got {S3NotificationRuleChecks.Repr(S3NotificationRuleChecks.ByKey(s))}");
        var routed = S3NotificationRuleChecks.ByKey(seen);
        Ensure(
            S3NotificationRuleChecks.SameRoutes(routed, new() { [reportCsv] = ["reports"], [exportCsv] = ["csv"] }),
            $"creation events were routed as {S3NotificationRuleChecks.Repr(routed)}");
    }

    /// <summary><c>_rule</c>: a queue rule on object creation filtered by the given prefix and/or suffix.</summary>
    private static QueueConfiguration Rule(string id, string arn, params (string Name, string Value)[] filters) =>
        S3NotificationRuleChecks.Rule(id, arn, ["s3:ObjectCreated:*"], filters);

    private static object?[] Pairs(params (string Name, string Value)[] pairs) => [.. pairs.Select(p => (object?)new object?[] { p.Name, p.Value })];

    /// <summary><c>_filters</c>: id to sorted (name, value) filter rules of each stored queue rule.</summary>
    private static async Task<Dictionary<string, object?>> StoredFilters(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.StoredQueueRules(s3, bucket)).ToDictionary(
            r => r.Id,
            r => (object?)S3NotificationRuleChecks.Filters(r)
                .OrderBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Value, StringComparer.Ordinal)
                .Select(f => (object?)new object?[] { f.Name, f.Value }).ToArray());
}
