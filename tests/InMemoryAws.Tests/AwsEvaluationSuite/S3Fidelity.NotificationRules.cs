using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>One S3 event record as the filter-overlap checks keep it: <c>(eventName, configurationId, key)</c>.</summary>
public sealed record S3EventRecordTriple(string EventName, string ConfigurationId, string Key)
{
    public override string ToString() => $"({Py.Repr(EventName)}, {Py.Repr(ConfigurationId)}, {Py.Repr(Key)})";
}

/// <summary>
/// What the notification filter-overlap checks (<c>s3__sqs.notification-*-rejected</c>) share: their
/// <c>_wait_budget</c>, a bucket created under a name chosen beforehand, and their calibrated
/// delivery window (poll until the expected records arrive, keep receiving for three times that
/// latency, then until the queue counts nothing and one more receive is empty).
/// </summary>
public static class S3NotificationRuleChecks
{
    /// <summary><c>_wait_budget(ctx, cap)</c>: at most <paramref name="cap"/> seconds, inside what the runner leaves less 30 s, never below 5.</summary>
    public static double WaitBudget(FidelityContext ctx, double cap)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 30.0));
    }

    /// <summary>
    /// <c>s3.create_bucket(Bucket=name, ...)</c> in the check's region, emptied and deleted at cleanup,
    /// then <c>put_bucket_tagging</c> with <c>{"sim2real": check}</c>.
    /// </summary>
    public static async Task CreateNamedBucket(FidelityContext ctx, string bucket, string? check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        var request = new PutBucketRequest { BucketName = bucket, UseClientRegion = false };
        if (ctx.Region != "us-east-1")
        {
            request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) };
        }

        await s3.PutBucketAsync(request);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        if (check is not null)
        {
            await S3Fidelity.TagBucket(s3, bucket, check);
        }
    }

    /// <summary>
    /// A queue tagged <c>{"sim2real": check}</c> (deleted at cleanup) whose policy lets S3 send to it
    /// for <paramref name="bucket"/> only (<c>ArnEquals aws:SourceArn</c>, <c>aws:SourceAccount</c>).
    /// </summary>
    public static Task<(string Url, string Arn)> OwnedQueue(FidelityContext ctx, string namePrefix, string bucket, string check) =>
        S3Fidelity.GrantedEventQueue(ctx, namePrefix, $"arn:aws:s3:::{bucket}", "ArnEquals", new Dictionary<string, string> { ["sim2real"] = check });

    /// <summary>
    /// The checks' <c>_queue(ctx, sqs, prefix, attrs)</c>: a queue named <paramref name="prefix"/> plus 12
    /// hex digits, with <paramref name="attributes"/>, tagged <c>{"sim2real-check": check}</c> and deleted
    /// at cleanup; returns its URL and ARN.
    /// </summary>
    public static async Task<(string Url, string Arn)> CheckQueue(FidelityContext ctx, string prefix, string check, Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName(prefix),
            Attributes = attributes ?? [],
            Tags = new() { ["sim2real-check"] = check },
        })).QueueUrl;
        ctx.OnCleanup(() => S3Fidelity.NotificationDeleteQueue(sqs, url));
        return (url, await S3Fidelity.NotificationQueueArn(sqs, url));
    }

    /// <summary>
    /// The checks' <c>_allow_service(sqs, queue, principal, source_arn)</c>: a queue policy letting
    /// <paramref name="principal"/> <c>sqs:SendMessage</c>, pinned to <paramref name="sourceArn"/> (<c>ArnEquals</c>).
    /// </summary>
    public static Task AllowService(IAmazonSQS sqs, string url, string arn, string principal, string? sourceArn)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        var statement = new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = principal },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = arn,
        };
        if (sourceArn is not null)
        {
            statement["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = sourceArn } };
        }

        var policy = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) };
        return sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });
    }

    /// <summary>
    /// The checks' first put (<c>_first_put</c>, <c>_configure</c>, <c>_install</c>): retried only while S3
    /// answers that it could not yet validate the queue destination.
    /// </summary>
    public static Task PutFirst(FidelityContext ctx, IAmazonS3 s3, string bucket, IReadOnlyList<QueueConfiguration> rules) =>
        S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, rules, WaitBudget(ctx, 90.0));

    /// <summary>A queue rule on <paramref name="events"/> with the given filter rules (in order), none for no filter.</summary>
    public static QueueConfiguration Rule(string id, string queueArn, string[] events, params (string Name, string Value)[] filters) =>
        S3Fidelity.QueueRule(id, queueArn, events, filters);

    /// <summary>A stored rule's filter rules as <c>(Name, Value)</c>, in order; none when it has no filter.</summary>
    public static List<(string Name, string Value)> Filters(QueueConfiguration rule) => S3Fidelity.FilterRulesOf(rule);

    /// <summary>
    /// One receive (<c>WaitTimeSeconds=2</c>): each record appended to <paramref name="seen"/>, each
    /// message deleted; returns the number of messages.
    /// </summary>
    public static async Task<int> ReceiveInto(IAmazonSQS sqs, string url, List<S3EventRecordTriple> seen)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        ArgumentNullException.ThrowIfNull(seen);
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        var messages = got.Messages ?? [];
        foreach (var message in messages)
        {
            if (JsonNode.Parse(message.Body) is JsonObject body && body["Records"] is JsonArray records)
            {
                foreach (var record in records.OfType<JsonObject>())
                {
                    seen.Add(new S3EventRecordTriple(
                        (string)record["eventName"]!,
                        (string)record["s3"]!["configurationId"]!,
                        (string)record["s3"]!["object"]!["key"]!));
                }
            }

            await sqs.DeleteMessageAsync(url, message.ReceiptHandle);
        }

        return messages.Count;
    }

    /// <summary>
    /// The checks' calibrated delivery window: receives until <paramref name="arrived"/> holds (failing
    /// with <paramref name="missing"/> past a 120 s budget), keeps receiving for three times that
    /// latency (10 s floor) so a late extra delivery is kept, then until the queue counts nothing
    /// visible or in flight, and asserts one more receive is empty.
    /// </summary>
    public static async Task<List<S3EventRecordTriple>> RecordsUntil(
        FidelityContext ctx, IAmazonSQS sqs, string url, Func<List<S3EventRecordTriple>, bool> arrived, Func<List<S3EventRecordTriple>, string> missing)
    {
        ArgumentNullException.ThrowIfNull(arrived);
        ArgumentNullException.ThrowIfNull(missing);
        var started = FidelityTime.StartNew();
        var deadline = WaitBudget(ctx, 120.0);
        var seen = new List<S3EventRecordTriple>();
        while (!arrived(seen))
        {
            if (started.Elapsed.TotalSeconds > deadline)
            {
                throw FidelityAssert.Fail(missing(seen));
            }

            await ReceiveInto(sqs, url, seen);
        }

        // Calibrated window: no further delivery within 3x the latency this run measured (10 s floor).
        var window = FidelityTime.StartNew();
        var hold = WaitBudget(ctx, Math.Max(10.0, 3.0 * started.Elapsed.TotalSeconds));
        while (window.Elapsed.TotalSeconds < hold)
        {
            await ReceiveInto(sqs, url, seen);
        }

        var settle = FidelityTime.StartNew();
        var settleBy = WaitBudget(ctx, 60.0);
        while (await S3Fidelity.HeldMessages(sqs, url) != 0)
        {
            if (settle.Elapsed.TotalSeconds > settleBy)
            {
                throw FidelityAssert.Fail($"the queue still counts messages after the window; records {Py.Repr(seen)}");
            }

            await ReceiveInto(sqs, url, seen);
        }

        var last = await ReceiveInto(sqs, url, seen);
        FidelityAssert.Ensure(last == 0, $"a receive after the queue counted nothing still returned a message; records {Py.Repr(seen)}");
        return seen;
    }

    /// <summary>Key to the set of configuration ids that announced it: <c>{key: {cid, ...}}</c>.</summary>
    public static Dictionary<string, SortedSet<string>> ByKey(IEnumerable<S3EventRecordTriple> seen)
    {
        var byKey = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var record in seen)
        {
            if (!byKey.TryGetValue(record.Key, out var ids))
            {
                byKey[record.Key] = ids = new SortedSet<string>(StringComparer.Ordinal);
            }

            ids.Add(record.ConfigurationId);
        }

        return byKey;
    }

    /// <summary>Python's repr of a <c>{key: {cid, ...}}</c> map.</summary>
    public static string Repr(Dictionary<string, SortedSet<string>> byKey) =>
        "{" + string.Join(", ", byKey.Select(kv => $"{Py.Repr(kv.Key)}: {{{string.Join(", ", kv.Value.Select(v => Py.Repr(v)))}}}")) + "}";

    /// <summary>Whether two <c>{key: {cid, ...}}</c> maps are equal.</summary>
    public static bool SameRoutes(Dictionary<string, SortedSet<string>> got, Dictionary<string, string[]> want) =>
        got.Count == want.Count && want.All(kv => got.TryGetValue(kv.Key, out var ids) && ids.SetEquals(kv.Value));
}
