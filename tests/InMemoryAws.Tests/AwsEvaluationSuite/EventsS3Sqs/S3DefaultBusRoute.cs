using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsS3Sqs;

/// <summary>
/// What the <c>events__s3__sqs</c> checks about one bucket's events on the default bus share word
/// for word: <c>_wire</c> (a queue every <c>aws.s3</c> event for the bucket reaches through a rule),
/// <c>_receive</c>, <c>_collect_until</c> and <c>_prove_route_live</c>.
/// </summary>
public static class S3DefaultBusRoute
{
    /// <summary>
    /// <c>_wire(ctx, bucket)</c>: a queue that lets EventBridge rules in this account send to it, and a
    /// rule matching every default-bus <c>aws.s3</c> event for <paramref name="bucket"/> that targets it;
    /// all removed at cleanup. Returns the queue's URL.
    /// </summary>
    public static async Task<string> Wire(FidelityContext ctx, string bucket, string namePrefix = "sim2real-behav-s3eb-")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var ev = ctx.Events;
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(FidelityContext.UniqueName(namePrefix))).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = await S3Fidelity.NotificationQueueArn(sqs, url);
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = arn,
                ["Condition"] = new JsonObject
                {
                    ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:events:{ctx.Region}:{ctx.Account}:rule/*" },
                },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });
        var rule = FidelityContext.UniqueName(namePrefix);
        await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            State = RuleState.ENABLED,
            EventPattern = new JsonObject
            {
                ["source"] = new JsonArray("aws.s3"),
                ["detail"] = new JsonObject { ["bucket"] = new JsonObject { ["name"] = new JsonArray(bucket) } },
            }.ToJsonString(),
        });
        ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule }));
        var response = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, Targets = [new Target { Id = "q", Arn = arn }] });
        ctx.OnCleanup(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, Ids = ["q"] }));
        Ensure(
            response.FailedEntryCount == 0,
            $"put_targets failed: {Py.Repr(response.FailedEntries?.Select(f => f.ErrorMessage).ToList())}");
        return url;
    }

    /// <summary>
    /// <c>_receive(sqs, url, wait_s)</c>: one receive of up to 10 envelopes, waiting up to
    /// <paramref name="waitSeconds"/>, deleting what it read (in one batch).
    /// </summary>
    public static async Task<List<JsonObject>> Receive(IAmazonSQS sqs, string url, int waitSeconds = 10)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = waitSeconds });
        var messages = response.Messages ?? [];
        if (messages.Count > 0)
        {
            await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. messages.Select((m, i) => new DeleteMessageBatchRequestEntry { Id = $"d{i}", ReceiptHandle = m.ReceiptHandle })],
            });
        }

        return [.. messages.Select(m => JsonNode.Parse(m.Body)!.AsObject())];
    }

    /// <summary><c>e["detail"]["object"]["key"]</c>.</summary>
    public static string? ObjectKey(JsonObject envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return (string?)envelope["detail"]?["object"]?["key"];
    }

    /// <summary><c>e["detail-type"]</c>.</summary>
    public static string? DetailType(JsonObject envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return (string?)envelope["detail-type"];
    }

    /// <summary>
    /// <c>_collect_until(sqs, url, key, done, budget_s)</c>: envelopes naming <paramref name="key"/>
    /// until <paramref name="done"/> holds or <paramref name="budgetSeconds"/> runs out. With
    /// <paramref name="boundWait"/>, each receive waits no longer than the time left.
    /// </summary>
    public static async Task<List<JsonObject>> CollectUntil(
        IAmazonSQS sqs, string url, string key, Func<List<JsonObject>, bool> done, double budgetSeconds, bool boundWait = false)
    {
        ArgumentNullException.ThrowIfNull(done);
        var got = new List<JsonObject>();
        var elapsed = FidelityTime.StartNew();
        while (elapsed.Elapsed.TotalSeconds < budgetSeconds && !done(got))
        {
            var wait = boundWait ? (int)Math.Min(10.0, Math.Max(0.0, budgetSeconds - elapsed.Elapsed.TotalSeconds)) : 10;
            got.AddRange((await Receive(sqs, url, wait)).Where(e => ObjectKey(e) == key));
        }

        return got;
    }

    /// <summary>
    /// <c>_prove_route_live(s3, sqs, url, bucket, budget_s)</c>: puts disposable objects on throwaway
    /// keys until one's "Object Created" envelope turns up (each round waiting up to
    /// <paramref name="roundSeconds"/>), so the measured action runs only once the route is live.
    /// </summary>
    public static async Task ProveRouteLive(IAmazonS3 s3, IAmazonSQS sqs, string url, string bucket, double budgetSeconds, double roundSeconds = 15.0)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var elapsed = FidelityTime.StartNew();
        var attempt = 0;
        while (elapsed.Elapsed.TotalSeconds < budgetSeconds)
        {
            var probeKey = $"route-check/{attempt}";
            attempt++;
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = probeKey, ContentBody = "route-check" });
            var roundEnd = Math.Min(budgetSeconds, elapsed.Elapsed.TotalSeconds + roundSeconds);
            while (elapsed.Elapsed.TotalSeconds < roundEnd)
            {
                var hits = (await Receive(sqs, url)).Where(e => DetailType(e) == "Object Created" && ObjectKey(e) == probeKey);
                if (hits.Any())
                {
                    return;
                }
            }
        }

        throw Fail($"no warm-up Object Created reached the queue within {budgetSeconds:F0}s of attaching the rule");
    }

    /// <summary>
    /// <c>s3.put_bucket_notification_configuration(Bucket=bucket, NotificationConfiguration={"EventBridgeConfiguration": {}})</c>,
    /// turned off again (<c>NotificationConfiguration={}</c>) at cleanup.
    /// </summary>
    public static async Task EnableEventBridge(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(s3);
        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket, EventBridgeConfiguration = new EventBridgeConfiguration() });
        ctx.OnCleanup(() => s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket }));
    }
}
