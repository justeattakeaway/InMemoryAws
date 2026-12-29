// Translated from behavioral/events__s3/check_s3_object_created_event_reaches_the_rule_queue_with_the_key_size_and_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.S3.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsS3;

/// <summary>events__s3.s3-object-created-event-reaches-the-rule-queue-with-the-key-size-and-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjectCreatedEventReachesTheRuleQueueWithTheKeySizeAndEtag
{
    private const string Check = "s3-object-created-event-reaches-the-rule-queue-with-the-key-size-and-etag";
    private const string Source = "aws.s3";
    private const string DetailType = "Object Created";

    // PutObject is cheap and repeatable: a new key per attempt covers a rule not yet in effect.
    private const int Attempts = 3;
    private const double PollS = 60;

    // The beats, in order; a failure names the one it stopped in.
    private static readonly string[] Phases = ["wire", "trigger", "far_end"];

    /// <summary>The bucket under test, its partition, and what was put in it: key to (size, ETag).</summary>
    private sealed record Service(string Bucket, string Partition, Dictionary<string, (int Size, string ETag)> Puts);

    /// <summary>
    /// A PutObject into a bucket whose notification configuration turns on EventBridge puts an
    /// Object Created event on the default bus; the rule's queue receives it with the bucket,
    /// key, size, ETag, reason PutObject and the requester's account.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ev-events.html
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-use-resource-based.html
    /// </summary>
    [Test]
    [DisplayName("events__s3.s3-object-created-event-reaches-the-rule-queue-with-the-key-size-and-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Service svc = null!;
        string url = null!;
        JsonObject @event = null!;
        await Phase("wire", async () =>
        {
            var bucket = await NotifyingBucket(ctx);
            (url, var partition) = await Wire(ctx, bucket);
            svc = new Service(bucket, partition, []);
        });
        await Phase("trigger", async () => @event = await Deliver(ctx, svc, url));
        await Phase("far_end", () =>
        {
            AssertEnvelope(ctx, svc, @event);
            AssertDetail(ctx, svc, @event);
            return Task.CompletedTask;
        });
    }

    /// <summary><c>_service</c>: a bucket whose notification configuration sends its events to EventBridge.</summary>
    private static async Task<string> NotifyingBucket(FidelityContext ctx)
    {
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ebs3-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket, EventBridgeConfiguration = new EventBridgeConfiguration() });
        return bucket;
    }

    /// <summary><c>_wire</c>: a default-bus rule for the bucket's Object Created events whose one target is a new queue that admits it.</summary>
    private static async Task<(string Url, string Partition)> Wire(FidelityContext ctx, string bucket)
    {
        var sqs = ctx.Sqs;
        var events = ctx.Events;
        var name = FidelityContext.UniqueName("sim2real-eb-");
        string[] queueGone = [QueueGone, "QueueDoesNotExist"];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), queueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var partition = arn.Split(':')[1];
        var rule = name + "-rule";
        var ruleArn = $"arn:{partition}:events:{ctx.Region}:{ctx.Account}:rule/{rule}";
        await AllowEventBridge(ctx, url, arn, ruleArn);
        ctx.OnCleanup(Teardown(
            () => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = "" } }), queueGone));
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray(Source),
            ["detail-type"] = new JsonArray(DetailType),
            ["detail"] = new JsonObject { ["bucket"] = new JsonObject { ["name"] = new JsonArray(bucket) } },
        };
        var got = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventPattern = Dumps(pattern), Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule }), NotFound));
        Ensure(got == ruleArn, $"PutRule returned {Repr(got)}, expected {Repr(ruleArn)}");
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, Targets = [new Target { Id = "queue", Arn = arn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, Ids = ["queue"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"the queue target was refused: {FailedTargets(put)}");
        return (url, partition);
    }

    private static async Task Trigger(FidelityContext ctx, Service svc, int attempt)
    {
        var key = $"{svc.Bucket}/object-{attempt}.txt";
        var body = Encoding.UTF8.GetBytes($"{svc.Bucket} attempt {attempt}");
        using var stream = new MemoryStream(body);
        var etag = (await ctx.S3.PutObjectAsync(new PutObjectRequest { BucketName = svc.Bucket, Key = key, InputStream = stream })).ETag.Trim('"');
        Ensure(etag == Convert.ToHexStringLower(MD5.HashData(body)), $"PutObject ETag was {Repr(etag)}");
        svc.Puts[key] = (body.Length, etag);
    }

    /// <summary>
    /// <c>_deliver</c>: fire the trigger (again, up to <see cref="Attempts"/> times) until an event for
    /// one of the objects put reaches the queue; return it.
    /// </summary>
    private static async Task<JsonObject> Deliver(FidelityContext ctx, Service svc, string url)
    {
        // By message id, in the order they arrived.
        var seen = new List<(string MessageId, JsonObject Event)>();
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var fired = FidelityTime.StartNew();
            await Trigger(ctx, svc, attempt);
            var budget = Math.Max(0.0, Math.Min(PollS, ctx.TimeLeftSeconds - 45.0));
            while (true)
            {
                await Drain(ctx, url, seen);
                var hit = seen.Select(s => s.Event).FirstOrDefault(e => Text(e["detail"]?["object"]?["key"]) is { } key && svc.Puts.ContainsKey(key));
                if (hit is not null)
                {
                    return hit;
                }

                if (fired.Elapsed.TotalSeconds > budget)
                {
                    break;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }

        var got = seen.Select(s => (Text(s.Event["source"]), Text(s.Event["detail-type"]))).Distinct().Order().ToList();
        var last = seen.Count == 0 ? "[]" : $"[{Dumps(seen[^1].Event["detail"])}]";
        throw Fail(
            $"no {Repr(DetailType)} event for this run reached the queue after {Attempts} trigger(s); " +
            $"it held {seen.Count} message(s) of {Repr(got)}, the last with detail {last[..Math.Min(400, last.Length)]}");
    }

    /// <summary><c>_drain</c>: move every message now on the queue into <paramref name="seen"/>, by message id.</summary>
    private static async Task Drain(FidelityContext ctx, string url, List<(string MessageId, JsonObject Event)> seen)
    {
        var sqs = ctx.Sqs;
        while (true)
        {
            var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            if (messages.Count == 0)
            {
                return;
            }

            foreach (var m in messages)
            {
                var body = Parse(m.Body);
                var known = seen.FindIndex(s => s.MessageId == m.MessageId);
                if (known >= 0)
                {
                    seen[known] = (m.MessageId, body);
                }
                else
                {
                    seen.Add((m.MessageId, body));
                }

                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }
    }

    /// <summary>The envelope every AWS service event carries, for this run's source and detail type.</summary>
    private static void AssertEnvelope(FidelityContext ctx, Service svc, JsonObject @event)
    {
        Ensure(Text(@event["source"]) == Source, $"source was {Repr(@event["source"])}");
        Ensure(Text(@event["detail-type"]) == DetailType, $"detail-type was {Repr(@event["detail-type"])}");
        Ensure(Text(@event["version"]) == "0", $"version was {Repr(@event["version"])}");
        Ensure(Text(@event["account"]) == ctx.Account, "account was not the caller's account");
        Ensure(Text(@event["region"]) == ctx.Region, $"region was {Repr(@event["region"])}");
        Ensure(!string.IsNullOrEmpty(Text(@event["id"])), $"id was {Repr(@event["id"])}");
        Ensure(Text(@event["time"])?.EndsWith('Z') == true, $"time was {Repr(@event["time"])}");
        var want = new JsonArray($"arn:{svc.Partition}:s3:::{svc.Bucket}");
        Ensure(JsonNode.DeepEquals(@event["resources"], want), $"resources were {Repr(@event["resources"])}, expected {Repr(want)}");
    }

    private static void AssertDetail(FidelityContext ctx, Service svc, JsonObject @event)
    {
        var d = @event["detail"]!.AsObject();
        var key = d["object"]!["key"]!.GetValue<string>();
        var (size, etag) = svc.Puts[key];
        Ensure(Text(d["version"]) == "0", $"detail.version was {Repr(d["version"])}");
        Ensure(JsonNode.DeepEquals(d["bucket"], new JsonObject { ["name"] = svc.Bucket }), $"detail.bucket was {Repr(d["bucket"])}");
        var obj = d["object"]!.DeepClone().AsObject();
        obj.Remove("sequencer");
        Ensure(
            JsonNode.DeepEquals(obj, Parse(Dumps(new JsonObject { ["key"] = key, ["size"] = size, ["etag"] = etag }))),
            $"detail.object was {Repr(d["object"])}");
        Ensure(Text(d["object"]!["sequencer"]) is not null, "detail.object has no sequencer");
        Ensure(Text(d["reason"]) == "PutObject", $"detail.reason was {Repr(d["reason"])}");
        Ensure(Text(d["requester"]) == ctx.Account, "detail.requester was not the caller's account");
        foreach (var field in new[] { "request-id", "source-ip-address" })
        {
            Ensure(!string.IsNullOrEmpty(Text(d[field])), $"detail.{field} was {Repr(d[field])}");
        }
    }

    /// <summary>A JSON string's value; <see langword="null"/> for anything else.</summary>
    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary><c>_Journal.phase</c>: names the phase a failure happened in.</summary>
    private static async Task Phase(string name, Func<Task> body)
    {
        var tag = $"[phase {Array.IndexOf(Phases, name) + 1}/{Phases.Length} {name}]";
        try
        {
            await body();
        }
        catch (FidelityAssertionException ex)
        {
            throw Fail($"{tag} {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"{tag} {ex.GetType().Name}: {ex.Message}", ex);
        }
    }
}
