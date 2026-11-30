// Translated from behavioral/s3__sqs/check_notification_nested_prefixes_for_one_event_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.notification-nested-prefixes-for-one-event-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationNestedPrefixesForOneEventRejected
{
    private const string Check = "notification-nested-prefixes-for-one-event-rejected";
    private const string OverlapMessage =
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.";

    /// <summary>
    /// Two rules for one event type whose prefixes nest (a key can begin with both) are refused,
    /// leaving the prior configuration routing; the same rules with disjoint prefixes are accepted.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.notification-nested-prefixes-for-one-event-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = FidelityContext.UniqueName("sim2real-nested-");
        var (queueUrl, queueArn) = await S3NotificationRuleChecks.OwnedQueue(ctx, "sim2real-nested-q-", bucket, Check);
        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);

        const string @event = "s3:ObjectCreated:*";
        var outer = Rule("outer-photos", queueArn, @event, "photos/");
        await S3NotificationRuleChecks.PutFirst(ctx, s3, bucket, [outer]);

        var inner = Rule("inner-photos", queueArn, @event, "photos/2024/");
        var err = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [outer, inner]),
            "the configuration was expected to be refused but was accepted");
        Ensure(
            err == ("InvalidArgument", OverlapMessage),
            $"rules on prefixes photos/ and photos/2024/ for {@event} answered {S3Fidelity.Repr(err)}, expected InvalidArgument with {Py.Repr(OverlapMessage)}");

        var stored = await StoredRules(s3, bucket);
        Ensure(
            Py.Equal(stored, Shape(("outer-photos", @event, "photos/"))),
            $"after the refused put the stored rules are {Py.Repr(stored)}, expected only outer-photos");

        var sibling = Rule("sibling-logs", queueArn, @event, "logs/");
        await S3Fidelity.PutQueueRules(s3, bucket, [outer, sibling]);
        stored = await StoredRules(s3, bucket);
        Ensure(
            Py.Equal(stored, Shape(("outer-photos", @event, "photos/"), ("sibling-logs", @event, "logs/"))),
            $"the disjoint-prefix configuration was stored as {Py.Repr(stored)}");

        const string nestedKey = "photos/2024/beach.txt";
        const string logsKey = "logs/app.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = nestedKey, ContentBody = "nested" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = logsKey, ContentBody = "log line" });
        string[] keys = [nestedKey, logsKey];
        var seen = await S3NotificationRuleChecks.RecordsUntil(
            ctx, sqs, queueUrl,
            s => keys.All(k => s.Exists(r => r.Key == k)),
            s => $"no event arrived for {Py.Repr(keys.Where(k => !s.Exists(r => r.Key == k)).Order(StringComparer.Ordinal).ToList())}; saw {Py.Repr(s)}");
        var routed = S3NotificationRuleChecks.ByKey(seen.Where(r => keys.Contains(r.Key)));
        Ensure(
            S3NotificationRuleChecks.SameRoutes(routed, new() { [nestedKey] = ["outer-photos"], [logsKey] = ["sibling-logs"] }),
            $"events were routed as {S3NotificationRuleChecks.Repr(routed)}; the nested key belongs to outer-photos alone");
    }

    private static QueueConfiguration Rule(string id, string queueArn, string @event, string prefix) =>
        S3NotificationRuleChecks.Rule(id, queueArn, [@event], ("prefix", prefix));

    private static Dictionary<string, object?> Shape(params (string Id, string Event, string Prefix)[] rules) =>
        rules.ToDictionary(r => r.Id, r => (object?)new object?[] { new[] { r.Event }, new[] { r.Prefix } });

    /// <summary><c>_stored_rules</c>: rule id to (events, prefixes) as GetBucketNotificationConfiguration reads it back.</summary>
    private static async Task<Dictionary<string, object?>> StoredRules(IAmazonS3 s3, string bucket)
    {
        var output = new Dictionary<string, object?>();
        foreach (var rule in await S3Fidelity.StoredQueueRules(s3, bucket))
        {
            var prefixes = S3NotificationRuleChecks.Filters(rule).Where(f => f.Name == "Prefix").Select(f => f.Value).ToArray();
            output[rule.Id] = new object?[] { rule.Events.Select(e => (string)e).ToArray(), prefixes };
        }

        return output;
    }
}
