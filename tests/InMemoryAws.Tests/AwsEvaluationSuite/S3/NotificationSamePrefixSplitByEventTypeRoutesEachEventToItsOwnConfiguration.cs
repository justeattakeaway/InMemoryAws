// Translated from behavioral/s3/check_notification_same_prefix_split_by_event_type_routes_each_event_to_its_own_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.SQS;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.notification-same-prefix-split-by-event-type-routes-each-event-to-its-own-configuration</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationSamePrefixSplitByEventTypeRoutesEachEventToItsOwnConfiguration
{
    private const string Check = "notification-same-prefix-split-by-event-type-routes-each-event-to-its-own-configuration";
    private const string Prefix = "image/";
    private const string OverlapMessage =
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.";

    /// <summary>
    /// Two queue configurations on the same prefix are accepted when their event types differ, and
    /// each event is delivered under its own configuration Id; a third configuration on that prefix
    /// sharing an event type is refused InvalidArgument and the stored configuration is unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.notification-same-prefix-split-by-event-type-routes-each-event-to-its-own-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-nsp-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var (url, queueArn) = await S3Fidelity.GrantedEventQueue(
            ctx, "sim2real-behav-nsp-", $"arn:aws:s3:::{bucket}", "ArnEquals", new Dictionary<string, string> { ["sim2real"] = Check });

        QueueConfiguration QueueConfig(string id, string[] events) => S3Fidelity.QueueRule(id, queueArn, events, ("Prefix", Prefix));

        QueueConfiguration[] split = [QueueConfig("on-put", ["s3:ObjectCreated:Put"]), QueueConfig("on-remove", ["s3:ObjectRemoved:*"])];
        await S3Fidelity.PutQueueRules(s3, bucket, split);

        var accepted = new Dictionary<string, object?>
        {
            ["on-put"] = ById("s3:ObjectCreated:Put"),
            ["on-remove"] = ById("s3:ObjectRemoved:*"),
        };
        var stored = ByIds(await S3Fidelity.StoredQueueRules(s3, bucket));
        Ensure(Py.Equal(stored, accepted), $"stored queue configurations read back as {Py.Repr(stored)}");

        // The later key's events are the control: waiting for them too leaves time for any record
        // the first key's events would produce under the other configuration.
        var keys = new[] { "pic-", "later-" }.Select(stem => $"{Prefix}{FidelityContext.UniqueName(stem)}.png").ToList();
        foreach (var key in keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream([0x89, .. "PNG-bytes"u8.ToArray()]) });
            await s3.DeleteObjectAsync(bucket, key);
        }

        HashSet<(string?, string?)> want = [("ObjectCreated:Put", "on-put"), ("ObjectRemoved:Delete", "on-remove")];
        var got = await PairsByKey(ctx, sqs, url, keys.ToDictionary(k => k, _ => want));
        Ensure(
            got.Count == keys.Count && keys.All(k => got.TryGetValue(k, out var pairs) && pairs.SetEquals(want)),
            $"records delivered per key as {Repr(got)}; expected each key's PUT only under 'on-put' and its DELETE only under 'on-remove'");

        // ObjectCreated:* shares ObjectCreated:Put with "on-put" on the identical prefix.
        QueueConfiguration[] clash = [.. split, QueueConfig("on-any-create", ["s3:ObjectCreated:*"])];
        var refused = await S3Fidelity.ErrorPair(() => S3Fidelity.PutQueueRules(s3, bucket, clash), "the call was accepted");
        Ensure(
            refused == ("InvalidArgument", OverlapMessage),
            $"a third configuration sharing an event type on {Py.Repr(Prefix)} gave {S3Fidelity.Repr(refused)}, expected ('InvalidArgument', {Py.Repr(OverlapMessage)})");

        var after = ByIds(await S3Fidelity.StoredQueueRules(s3, bucket));
        Ensure(Py.Equal(after, accepted), $"after the refused put the stored queue configurations read {Py.Repr(after)}, expected the accepted {Py.Repr(accepted)}");
    }

    private static object?[] ById(string @event) =>
        [new[] { @event }, new[] { new Dictionary<string, object?> { ["Name"] = "Prefix", ["Value"] = Prefix } }];

    /// <summary><c>_by_id(stored)</c>: config id to (events, filter rules).</summary>
    private static Dictionary<string, object?> ByIds(List<QueueConfiguration> stored) =>
        stored.ToDictionary(c => c.Id, c => (object?)new object?[]
        {
            c.Events.Select(e => (string)e).ToArray(),
            S3Fidelity.FilterRulesOf(c).Select(f => new Dictionary<string, object?> { ["Name"] = f.Name, ["Value"] = f.Value }).ToArray(),
        });

    /// <summary>
    /// <c>_pairs_by_key(ctx, sqs, url, expected)</c>: polls until every expected (eventName,
    /// configurationId) pair has arrived for its key, keeping every record read along the way.
    /// </summary>
    private static async Task<Dictionary<string, HashSet<(string?, string?)>>> PairsByKey(
        FidelityContext ctx, IAmazonSQS sqs, string url, Dictionary<string, HashSet<(string?, string?)>> expected)
    {
        var budget = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 60.0));
        var elapsed = FidelityTime.StartNew();
        var got = new Dictionary<string, HashSet<(string?, string?)>>();
        while (elapsed.Elapsed.TotalSeconds < budget)
        {
            foreach (var record in await S3Fidelity.ReceiveEventRecords(sqs, url, waitSeconds: 5))
            {
                var pair = ((string?)record["eventName"], (string?)record["s3"]!["configurationId"]);
                var key = S3Fidelity.RecordKey(record);
                if (!got.TryGetValue(key, out var pairs))
                {
                    got[key] = pairs = [];
                }

                pairs.Add(pair);
            }

            if (expected.All(e => got.TryGetValue(e.Key, out var pairs) && e.Value.IsSubsetOf(pairs)))
            {
                return got;
            }
        }

        throw Fail($"not every expected record arrived; expected {Repr(expected)}, got {Repr(got)}");
    }

    private static string Repr(Dictionary<string, HashSet<(string?, string?)>> byKey) =>
        "{" + string.Join(", ", byKey.Select(e => $"{Py.Repr(e.Key)}: {{{string.Join(", ", e.Value.Select(p => $"({Py.Repr(p.Item1)}, {Py.Repr(p.Item2)})"))}}}")) + "}";
}
