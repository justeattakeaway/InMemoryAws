// Translated from behavioral/s3/check_notification_nested_suffixes_under_one_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.notification-nested-suffixes-under-one-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationNestedSuffixesUnderOnePrefixRejected
{
    private const string Event = "s3:ObjectCreated:*";
    private static readonly (string? Code, string? Message) Ambiguous = (
        "InvalidArgument",
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.");

    /// <summary>
    /// Two event rules whose suffixes nest (one ends the other) are refused as ambiguous under one
    /// prefix and the stored rules stay; under disjoint prefixes the same suffixes install and route
    /// each new object only to its own queue.
    /// </summary>
    [Test]
    [DisplayName("s3.notification-nested-suffixes-under-one-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "nsfx-");

        var (allUrl, allArn) = await S3Fidelity.GrantedEventQueue(ctx, "nsfx-q-", $"arn:aws:s3:*:*:{bucket}");
        var (repUrl, repArn) = await S3Fidelity.GrantedEventQueue(ctx, "nsfx-q-", $"arn:aws:s3:*:*:{bucket}");

        // Positive control: sibling suffixes under one prefix do not overlap.
        QueueConfiguration[] sibling = [Rule("all-csv", allArn, "in/", ".csv"), Rule("json", repArn, "in/", ".json")];
        await S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, sibling, Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds - 120)));
        var wantSibling = new Dictionary<string, object?> { ["all-csv"] = new[] { allArn, "in/", ".csv" }, ["json"] = new[] { repArn, "in/", ".json" } };
        var stored = await Stored(s3, bucket);
        Ensure(Py.Equal(stored, wantSibling), $"the sibling rules read back as {Py.Repr(stored)}");

        // "report.csv" ends with ".csv": under the same prefix the two rules overlap.
        QueueConfiguration[] nested = [Rule("all-csv", allArn, "in/", ".csv"), Rule("report", repArn, "in/", "report.csv")];
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutQueueRules(s3, bucket, nested), "the call was accepted");
        Ensure(got == Ambiguous, $"nested suffixes under one prefix were answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Ambiguous)}");
        var kept = await Stored(s3, bucket);
        Ensure(Py.Equal(kept, wantSibling), $"the refused put changed the stored rules to {Py.Repr(kept)}");

        // Legal neighbour: the identical suffixes under prefixes that cannot both start one key.
        QueueConfiguration[] disjoint = [Rule("all-csv", allArn, "in/", ".csv"), Rule("report", repArn, "out/", "report.csv")];
        await S3Fidelity.PutQueueRules(s3, bucket, disjoint);
        var wantDisjoint = new Dictionary<string, object?> { ["all-csv"] = new[] { allArn, "in/", ".csv" }, ["report"] = new[] { repArn, "out/", "report.csv" } };
        stored = await Stored(s3, bucket);
        Ensure(Py.Equal(stored, wantDisjoint), $"the disjoint-prefix rules read back as {Py.Repr(stored)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "in/daily.csv", ContentBody = "a,b\n" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "out/report.csv", ContentBody = "c,d\n" });
        var queues = new Dictionary<string, string> { ["all"] = allUrl, ["report"] = repUrl };
        var seen = new Dictionary<string, List<string>> { ["all"] = [], ["report"] = [] };
        await Collect(ctx, sqs, queues, seen, new() { ["all"] = "in/daily.csv", ["report"] = "out/report.csv" });

        // A second object per rule, written after the first ones were delivered, bounds the window in
        // which a stray copy of a first object could still reach the other queue.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "in/weekly.csv", ContentBody = "e,f\n" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "out/q4/report.csv", ContentBody = "g,h\n" });
        await Collect(ctx, sqs, queues, seen, new() { ["all"] = "in/weekly.csv", ["report"] = "out/q4/report.csv" });
        foreach (var (q, url) in queues)
        {
            var drained = false;
            for (var i = 0; i < 10; i++)
            {
                var late = await DrainKeys(sqs, url);
                if (late.Count == 0)
                {
                    drained = true;
                    break;
                }

                seen[q].AddRange(late);
            }

            Ensure(drained, $"the {q} queue was still delivering after 10 receives; read {Py.Repr(seen[q])}");
            var held = await S3Fidelity.HeldMessages(sqs, url);
            Ensure(held == 0, $"the {q} queue still holds {held} message(s) after an empty receive");
        }

        Ensure(seen["all"].ToHashSet().SetEquals(["in/daily.csv", "in/weekly.csv"]), $"the in/ .csv queue received keys {Py.Repr(seen["all"])}");
        Ensure(seen["report"].ToHashSet().SetEquals(["out/report.csv", "out/q4/report.csv"]), $"the out/ report.csv queue received keys {Py.Repr(seen["report"])}");
    }

    private static QueueConfiguration Rule(string id, string arn, string prefix, string suffix) =>
        S3Fidelity.QueueRule(id, arn, [Event], ("prefix", prefix), ("suffix", suffix));

    /// <summary><c>_stored(s3, bucket)</c>: rule id to (queue arn, prefix, suffix) as GetBucketNotificationConfiguration reads it.</summary>
    private static async Task<Dictionary<string, object?>> Stored(IAmazonS3 s3, string bucket)
    {
        var output = new Dictionary<string, object?>();
        foreach (var rule in await S3Fidelity.StoredQueueRules(s3, bucket))
        {
            var rules = S3Fidelity.FilterRulesOf(rule).ToDictionary(r => r.Name.ToLowerInvariant(), r => r.Value);
            output[rule.Id] = new[] { rule.Queue, rules.GetValueOrDefault("prefix", ""), rules.GetValueOrDefault("suffix", "") };
        }

        return output;
    }

    /// <summary><c>_collect(...)</c>: drains each queue into <paramref name="seen"/> until it holds its key in <paramref name="want"/>.</summary>
    private static async Task Collect(FidelityContext ctx, IAmazonSQS sqs, Dictionary<string, string> queues, Dictionary<string, List<string>> seen, Dictionary<string, string> want)
    {
        var budget = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 90));
        var elapsed = FidelityTime.StartNew();
        while (!queues.Keys.All(q => seen[q].Contains(want[q])))
        {
            Ensure(elapsed.Elapsed.TotalSeconds <= budget, $"event records did not reach both queues; read {Py.Repr(seen)}");
            foreach (var (q, url) in queues)
            {
                seen[q].AddRange(await DrainKeys(sqs, url));
            }
        }
    }

    /// <summary><c>_drain_keys(sqs, url)</c>: object keys of the event records waiting on the queue, deleting what it reads.</summary>
    private static async Task<List<string>> DrainKeys(IAmazonSQS sqs, string url) =>
        [.. (await S3Fidelity.ReceiveEventRecords(sqs, url, waitSeconds: 2)).Select(S3Fidelity.RecordKey)];
}
