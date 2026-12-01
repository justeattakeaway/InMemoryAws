// Translated from behavioral/s3/check_notification_overlapping_prefixes_route_by_disjoint_suffix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.SQS;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.notification-overlapping-prefixes-route-by-disjoint-suffix</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationOverlappingPrefixesRouteByDisjointSuffix
{
    private const string Check = "notification-overlapping-prefixes-route-by-disjoint-suffix";
    private const string Event = "s3:ObjectCreated:Put";
    private const string Ambiguous =
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if "
        + "the prefixes are overlapping for the same event type.";

    /// <summary>
    /// Two rules for one event type may share overlapping prefixes when their suffixes cannot both
    /// match; S3 then routes each upload by its prefix and suffix together, delivering a key that
    /// matches no rule nowhere, and an overlapping suffix is refused.
    /// </summary>
    [Test]
    [DisplayName("s3.notification-overlapping-prefixes-route-by-disjoint-suffix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-s3route-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var bucketArn = $"arn:aws:s3:::{bucket}";

        var tags = new Dictionary<string, string> { ["sim2real"] = Check };
        var (csvUrl, csvArn) = await S3Fidelity.GrantedEventQueue(ctx, "sim2real-s3route-csv-", bucketArn, "ArnEquals", tags);
        var (jsonUrl, jsonArn) = await S3Fidelity.GrantedEventQueue(ctx, "sim2real-s3route-json-", bucketArn, "ArnEquals", tags);
        QueueConfiguration[] accepted = [Rule("outer-csv", csvArn, "in/", ".csv"), Rule("inner-json", jsonArn, "in/sub/", ".json")];

        // A new queue policy can take a few seconds to be honoured by S3's destination test.
        await S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, accepted, Math.Max(20.0, Math.Min(120.0, ctx.TimeLeftSeconds - 120)));

        var stored = await S3Fidelity.StoredQueueRules(s3, bucket);
        Ensure(Py.Equal(Shape(stored), Shape(accepted)), $"stored queue rules are {Py.Repr(Shape(stored))}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [accepted[0], Rule("inner-csv", jsonArn, "in/sub/", ".csv")]),
            "the call was accepted");
        Ensure(got == ("InvalidArgument", Ambiguous), $"overlapping prefixes with an overlapping suffix gave {S3Fidelity.Repr(got)}");
        var after = await S3Fidelity.StoredQueueRules(s3, bucket);
        Ensure(Py.Equal(Shape(after), Shape(accepted)), $"the refused put changed the stored rules: {Py.Repr(Shape(after))}");

        // in/other.csv matches only the outer rule; in/other.json has the inner rule's suffix but
        // not its prefix, so it matches no rule at all.
        const string csvKey = "in/sub/report.csv";
        const string jsonKey = "in/sub/report.json";
        const string outerCsv = "in/other.csv";
        const string strayJson = "in/other.json";
        foreach (var key in new[] { csvKey, jsonKey, outerCsv, strayJson })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key });
        }

        var want = new Dictionary<string, HashSet<string>> { [csvUrl] = [csvKey, outerCsv], [jsonUrl] = [jsonKey] };
        var seen = new Dictionary<string, List<string>> { [csvUrl] = [], [jsonUrl] = [] };
        var start = FidelityTime.StartNew();
        var stop = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 90));
        while (!seen.All(entry => want[entry.Key].IsSubsetOf(entry.Value)))
        {
            foreach (var url in seen.Keys)
            {
                seen[url].AddRange(await Drain(sqs, url));
            }

            Ensure(start.Elapsed.TotalSeconds <= stop, $"not every matching upload was delivered; received {Py.Repr(seen)}");
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold both queues open for 3x the observed delivery latency so a misrouted copy shows up.
        var settle = FidelityTime.StartNew();
        var settleFor = Math.Max(10.0, 3 * latency);
        while (settle.Elapsed.TotalSeconds < settleFor)
        {
            foreach (var url in seen.Keys)
            {
                seen[url].AddRange(await Drain(sqs, url));
            }
        }

        // Second observable: once drained, neither queue counts a visible or in-flight message.
        var countsDeadline = FidelityTime.StartNew();
        var countsBudget = Math.Max(20.0, Math.Min(120.0, ctx.TimeLeftSeconds - 45));
        while (true)
        {
            var counts = new Dictionary<string, int>();
            foreach (var url in seen.Keys)
            {
                counts[url] = await S3Fidelity.HeldMessages(sqs, url);
            }

            if (counts.Values.All(c => c == 0))
            {
                break;
            }

            Ensure(countsDeadline.Elapsed.TotalSeconds <= countsBudget, $"the queues still count messages after the drain: {Py.Repr(counts)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            foreach (var url in seen.Keys)
            {
                seen[url].AddRange(await Drain(sqs, url));
            }
        }

        Ensure(
            seen[csvUrl].ToHashSet().SetEquals(want[csvUrl]),
            $"the .csv rule's queue received {Py.Repr(seen[csvUrl].Distinct().Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(want[csvUrl].Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            seen[jsonUrl].ToHashSet().SetEquals(want[jsonUrl]),
            $"the .json rule's queue received {Py.Repr(seen[jsonUrl].Distinct().Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(want[jsonUrl].Order(StringComparer.Ordinal).ToList())}");
    }

    private static QueueConfiguration Rule(string id, string arn, string prefix, string suffix) =>
        S3Fidelity.QueueRule(id, arn, [Event], ("Prefix", prefix), ("Suffix", suffix));

    /// <summary><c>_drain(sqs, url)</c>: object keys of the event records one poll receives.</summary>
    private static async Task<List<string>> Drain(IAmazonSQS sqs, string url) =>
        [.. (await S3Fidelity.ReceiveEventRecords(sqs, url, waitSeconds: 1)).Select(S3Fidelity.RecordKey)];

    /// <summary><c>_shape(rules)</c>: each rule's id, queue, events and lower-cased filter rules, sorted.</summary>
    private static List<string> Shape(IEnumerable<QueueConfiguration> rules) =>
        [.. rules.Select(r => string.Join(
                "|",
                r.Id,
                r.Queue,
                string.Join(",", r.Events.Select(e => (string)e)),
                string.Join(",", S3Fidelity.FilterRulesOf(r).Select(f => $"{f.Name.ToLowerInvariant()}={f.Value}").Order(StringComparer.Ordinal))))
            .Order(StringComparer.Ordinal)];
}
