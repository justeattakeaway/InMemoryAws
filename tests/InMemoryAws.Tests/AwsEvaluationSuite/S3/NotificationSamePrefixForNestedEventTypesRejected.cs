// Translated from behavioral/s3/check_notification_same_prefix_for_nested_event_types_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.notification-same-prefix-for-nested-event-types-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationSamePrefixForNestedEventTypesRejected
{
    private const string Prefix = "image/";
    private static readonly (string? Code, string? Message) Overlap = (
        "InvalidArgument",
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.");

    /// <summary>
    /// One prefix may filter two rules only when their event types are disjoint: ObjectCreated:*
    /// beside ObjectCreated:Put is refused, ObjectCreated:Put beside ObjectRemoved:* installs and
    /// sends each event only to its own queue.
    /// </summary>
    [Test]
    [DisplayName("s3.notification-same-prefix-for-nested-event-types-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "evty-");

        var (madeUrl, madeArn) = await S3Fidelity.GrantedEventQueue(ctx, "evty-q-", $"arn:aws:s3:*:*:{bucket}");
        var (goneUrl, goneArn) = await S3Fidelity.GrantedEventQueue(ctx, "evty-q-", $"arn:aws:s3:*:*:{bucket}");

        QueueConfiguration[] disjoint = [Config("created", madeArn, "s3:ObjectCreated:Put"), Config("removed", goneArn, "s3:ObjectRemoved:*")];
        await S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, disjoint, Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds - 120)));
        var want = new Dictionary<string, object?>
        {
            ["created"] = new object?[] { madeArn, new[] { "s3:ObjectCreated:Put" } },
            ["removed"] = new object?[] { goneArn, new[] { "s3:ObjectRemoved:*" } },
        };
        var read = await Read(s3, bucket);
        Ensure(Py.Equal(read, want), $"the disjoint event rules read back as {Py.Repr(read)}");

        // ObjectCreated:* includes ObjectCreated:Put, so the same prefix now matches one event twice.
        QueueConfiguration[] nested = [Config("created", madeArn, "s3:ObjectCreated:Put"), Config("removed", goneArn, "s3:ObjectCreated:*")];
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutQueueRules(s3, bucket, nested), "the call was accepted");
        Ensure(got == Overlap, $"nested event types under one prefix were answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Overlap)}");
        var after = await Read(s3, bucket);
        Ensure(Py.Equal(after, want), $"the refused put changed the stored rules to {Py.Repr(after)}");

        var key = $"{Prefix}tile.png";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream([0x89, .. "PNG"u8.ToArray()]) });
        await s3.DeleteObjectAsync(bucket, key);
        var urls = new Dictionary<string, string> { ["created"] = madeUrl, ["removed"] = goneUrl };
        var events = new Dictionary<string, List<(string, string)>> { ["created"] = [], ["removed"] = [] };
        await Await(ctx, sqs, urls, events, new() { ["created"] = ("ObjectCreated:Put", key), ["removed"] = ("ObjectRemoved:Delete", key) });

        // A second put and delete, made after the first pair was delivered, bound the window in which a
        // stray copy of a first event could still reach the other queue.
        var later = $"{Prefix}icon.png";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = later, InputStream = new MemoryStream([0x89, .. "PNG"u8.ToArray()]) });
        await s3.DeleteObjectAsync(bucket, later);
        await Await(ctx, sqs, urls, events, new() { ["created"] = ("ObjectCreated:Put", later), ["removed"] = ("ObjectRemoved:Delete", later) });
        foreach (var (q, url) in urls)
        {
            var drained = false;
            for (var i = 0; i < 10; i++)
            {
                var extra = await Events(sqs, url);
                if (extra.Count == 0)
                {
                    drained = true;
                    break;
                }

                events[q].AddRange(extra);
            }

            Ensure(drained, $"the {q} queue was still delivering after 10 receives; read {Repr(events[q])}");
            var left = await S3Fidelity.HeldMessages(sqs, url);
            Ensure(left == 0, $"the {q} queue still holds {left} message(s) after an empty receive");
        }

        HashSet<(string, string)> created = [("ObjectCreated:Put", key), ("ObjectCreated:Put", later)];
        HashSet<(string, string)> removed = [("ObjectRemoved:Delete", key), ("ObjectRemoved:Delete", later)];
        Ensure(events["created"].ToHashSet().SetEquals(created), $"the created-events queue received {Repr(events["created"])}");
        Ensure(events["removed"].ToHashSet().SetEquals(removed), $"the removed-events queue received {Repr(events["removed"])}");
    }

    private static QueueConfiguration Config(string ruleId, string arn, string @event) =>
        S3Fidelity.QueueRule(ruleId, arn, [@event], ("prefix", Prefix));

    /// <summary><c>_read(s3, bucket)</c>: config id to (queue arn, sorted events) as stored.</summary>
    private static async Task<Dictionary<string, object?>> Read(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.StoredQueueRules(s3, bucket)).ToDictionary(
            c => c.Id, c => (object?)new object?[] { c.Queue, c.Events.Select(e => (string)e).Order(StringComparer.Ordinal).ToArray() });

    /// <summary><c>_await(...)</c>: reads each queue into <paramref name="got"/> until it holds the pair <paramref name="need"/> names for it.</summary>
    private static async Task Await(FidelityContext ctx, IAmazonSQS sqs, Dictionary<string, string> urls, Dictionary<string, List<(string, string)>> got, Dictionary<string, (string, string)> need)
    {
        var budget = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 90));
        var elapsed = FidelityTime.StartNew();
        while (!urls.Keys.All(q => got[q].Contains(need[q])))
        {
            Ensure(elapsed.Elapsed.TotalSeconds <= budget, $"events did not reach both queues; read {Py.Repr(got.ToDictionary(g => g.Key, g => Repr(g.Value)))}");
            foreach (var (q, url) in urls)
            {
                got[q].AddRange(await Events(sqs, url));
            }
        }
    }

    /// <summary><c>_events(sqs, url)</c>: (eventName, key) pairs of the records waiting on the queue, deleting what it reads.</summary>
    private static async Task<List<(string, string)>> Events(IAmazonSQS sqs, string url) =>
        [.. (await S3Fidelity.ReceiveEventRecords(sqs, url, waitSeconds: 2)).Select(r => ((string)r["eventName"]!, S3Fidelity.RecordKey(r)))];

    private static string Repr(IEnumerable<(string Event, string Key)> pairs) =>
        "[" + string.Join(", ", pairs.Select(p => $"({Py.Repr(p.Event)}, {Py.Repr(p.Key)})")) + "]";
}
