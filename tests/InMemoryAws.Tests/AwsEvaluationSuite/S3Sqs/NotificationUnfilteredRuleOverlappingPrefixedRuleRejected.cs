// Translated from behavioral/s3__sqs/check_notification_unfiltered_rule_overlapping_prefixed_rule_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.notification-unfiltered-rule-overlapping-prefixed-rule-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationUnfilteredRuleOverlappingPrefixedRuleRejected
{
    private const string Check = "notification-unfiltered-rule-overlapping-prefixed-rule-rejected";
    private const string OverlapMessage =
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.";

    /// <summary>
    /// A rule with no key filter matches every key, so beside a prefixed rule for the same event it is
    /// refused as overlapping; on another event type it is accepted and fires for any key.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.notification-unfiltered-rule-overlapping-prefixed-rule-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = FidelityContext.UniqueName("sim2real-unfiltered-");
        var (queueUrl, queueArn) = await S3NotificationRuleChecks.OwnedQueue(ctx, "sim2real-unfiltered-q-", bucket, Check);
        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);

        const string created = "s3:ObjectCreated:*";
        var invoices = S3NotificationRuleChecks.Rule("invoices-created", queueArn, [created], ("prefix", "invoices/"));
        await S3NotificationRuleChecks.PutFirst(ctx, s3, bucket, [invoices]);

        var catchAll = S3NotificationRuleChecks.Rule("any-key", queueArn, [created]);
        var err = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [invoices, catchAll]),
            "the configuration was expected to be refused but was accepted");
        Ensure(
            err == ("InvalidArgument", OverlapMessage),
            $"an unfiltered {created} rule beside a prefix invoices/ rule answered {S3Fidelity.Repr(err)}, expected InvalidArgument with {Py.Repr(OverlapMessage)}");
        var only = new Dictionary<string, object?> { ["invoices-created"] = Shape(created, ("Prefix", "invoices/")) };
        var stored = await RulesById(s3, bucket);
        Ensure(Py.Equal(stored, only), $"the refused put changed the stored rules to {Py.Repr(stored)}");

        const string removed = "s3:ObjectRemoved:*";
        var catchAllRemoved = S3NotificationRuleChecks.Rule("any-key", queueArn, [removed]);
        await S3Fidelity.PutQueueRules(s3, bucket, [invoices, catchAllRemoved]);
        stored = await RulesById(s3, bucket);
        Ensure(
            Py.Equal(stored, new Dictionary<string, object?>(only) { ["any-key"] = Shape(removed) }),
            $"the unfiltered rule on {removed} was stored as {Py.Repr(stored)}");

        const string invoiceKey = "invoices/0001.txt";
        const string otherKey = "misc/notes.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = invoiceKey, ContentBody = "invoice" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = otherKey, ContentBody = "notes" });
        await s3.DeleteObjectAsync(bucket, invoiceKey);
        await s3.DeleteObjectAsync(bucket, otherKey);
        (string Family, string Key)[] wanted = [("ObjectCreated", invoiceKey), ("ObjectRemoved", invoiceKey), ("ObjectRemoved", otherKey)];
        HashSet<(string, string)> Have(List<S3EventRecordTriple> s) => [.. s.Select(r => (r.EventName.Split(':')[0], r.Key))];
        var seen = await S3NotificationRuleChecks.RecordsUntil(
            ctx, sqs, queueUrl,
            s => Have(s).IsSupersetOf(wanted),
            s => $"still waiting for {Py.Repr(wanted.Where(w => !Have(s).Contains(w)).OrderBy(w => w.Family, StringComparer.Ordinal).ThenBy(w => w.Key, StringComparer.Ordinal).ToList())}; records so far {Py.Repr(s)}");
        var routes = seen.Select(r => (r.EventName.Split(':')[0], r.ConfigurationId, r.Key)).Distinct()
            .OrderBy(r => r.Item1, StringComparer.Ordinal).ThenBy(r => r.ConfigurationId, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
        List<(string, string, string)> expected =
        [
            ("ObjectCreated", "invoices-created", invoiceKey),
            ("ObjectRemoved", "any-key", invoiceKey),
            ("ObjectRemoved", "any-key", otherKey),
        ];
        Ensure(routes.SequenceEqual(expected), $"events were routed as {Py.Repr(routes)}");
    }

    private static object?[] Shape(string @event, params (string Name, string Value)[] filters) =>
        [new[] { @event }, filters.Select(f => (object?)new object?[] { f.Name, f.Value }).ToArray()];

    /// <summary><c>_rules_by_id</c>: id to (events, filter rules as (name, value)) of the stored queue configurations.</summary>
    private static async Task<Dictionary<string, object?>> RulesById(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.StoredQueueRules(s3, bucket)).ToDictionary(
            r => r.Id,
            r => (object?)new object?[]
            {
                r.Events.Select(e => (string)e).ToArray(),
                S3NotificationRuleChecks.Filters(r).Select(f => (object?)new object?[] { f.Name, f.Value }).ToArray(),
            });
}
