using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The setup v1.0.2's <c>events__sqs/check_events_pattern_*</c> single-rule checks share (cidr list,
/// null beside a string, prefix by type, prefix on resources, wildcard on an array; each Python file
/// carries its own copy): a bus and a queue named <c>sim2real-xsvc-{slug}-</c>, a source
/// <c>sim2real.emit-...</c>, one rule whose only target <c>sink</c> is the queue (its policy admitting
/// only that rule), and the wait for the delivered cases (<c>detail.case</c>) with its hold and the
/// queue-depth check.
/// </summary>
public static class EventsCaseSink
{
    /// <summary>The bus, its ARN, the queue and the check's source, before the rule exists.</summary>
    public sealed record Sink(string Bus, string BusArn, string QueueUrl, string QueueArn, string Source);

    private static readonly string[] DepthNames =
    [
        "ApproximateNumberOfMessages",
        "ApproximateNumberOfMessagesNotVisible",
        "ApproximateNumberOfMessagesDelayed",
    ];

    /// <summary>The bus, then the queue, both <c>sim2real-xsvc-{slug}-</c> plus a unique suffix, and the source.</summary>
    public static async Task<Sink> Create(FidelityContext ctx, string check, string slug)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName($"sim2real-xsvc-{slug}-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(check) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName($"sim2real-xsvc-{slug}-"), Tags = new() { ["sim2real"] = check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return new Sink(bus, busArn, url, queueArn, $"sim2real.{FidelityContext.UniqueName("emit-")}");
    }

    /// <summary>
    /// The rule (<c>sim2real-xsvc-{slug}-</c>) with <paramref name="pattern"/>, the queue policy
    /// admitting only it, and its one target <c>sink</c>, the queue.
    /// </summary>
    public static async Task Route(FidelityContext ctx, Sink sink, string check, string slug, JsonObject pattern)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(sink);
        var events = ctx.Events;
        var rule = FidelityContext.UniqueName($"sim2real-xsvc-{slug}-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = sink.Bus, EventPattern = Dumps(pattern), Tags = Tags(check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = sink.Bus }), NotFound));
        await AllowEventBridge(ctx, sink.QueueUrl, sink.QueueArn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = sink.Bus, Targets = [new Target { Id = "sink", Arn = sink.QueueArn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = sink.Bus, Ids = ["sink"] }), NotFound));
        Ensure(added.FailedEntryCount == 0, $"PutTargets refused the queue: {FailedTargets(added)}");
    }

    /// <summary>A full event for TestEventPattern: the check's source, <paramref name="kind"/>, and the given resources and detail.</summary>
    public static string Probe(FidelityContext ctx, Sink sink, string id, string kind, JsonNode detail, JsonArray? resources = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(sink);
        return Dumps(new JsonObject
        {
            ["version"] = "0",
            ["id"] = id,
            ["detail-type"] = kind,
            ["source"] = sink.Source,
            ["account"] = ctx.Account,
            ["time"] = "2026-01-01T00:00:00Z",
            ["region"] = ctx.Region,
            ["resources"] = resources ?? [],
            ["detail"] = detail,
        });
    }

    /// <summary>
    /// The envelopes that arrived, by case (the first of each): read until every one of
    /// <paramref name="want"/> arrived (giving up after <c>min(180, max(30, time_left() - 60))</c>
    /// seconds, saying which <paramref name="noun"/> cases reached the queue), held for three times
    /// that latency more, and then the queue must count nothing waiting, in flight or delayed.
    /// </summary>
    public static async Task<Dictionary<string, JsonObject>> Arrivals(FidelityContext ctx, Sink sink, HashSet<string> want, string noun)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(want);
        var arrived = new Dictionary<string, JsonObject>();
        var started = FidelityTime.StartNew();
        var budget = Math.Min(180.0, Math.Max(30.0, ctx.TimeLeftSeconds - 60.0));
        while (!want.IsSubsetOf(arrived.Keys))
        {
            foreach (var env in await Take(ctx, sink.QueueUrl))
            {
                arrived.TryAdd(env["detail"]!["case"]!.GetValue<string>(), env);
            }

            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail(
                    $"after {Math.Round(budget, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture)}s only {Repr(Sorted(arrived.Keys))} of the {noun} cases " +
                    $"{Repr(Sorted(want))} reached the queue");
            }
        }

        var latency = started.Elapsed.TotalSeconds;

        // The wanted cases rode the same PutEvents call, so their arrival bounds the others' trip.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            foreach (var env in await Take(ctx, sink.QueueUrl))
            {
                arrived.TryAdd(env["detail"]!["case"]!.GetValue<string>(), env);
            }
        }

        // The queue itself must hold nothing either: every delivery was received and deleted above.
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = sink.QueueUrl, AttributeNames = [.. DepthNames] })).Attributes;
        var depth = DepthNames.ToDictionary(n => n, n => int.Parse(attrs[n], CultureInfo.InvariantCulture));
        Ensure(
            depth.Values.All(v => v == 0),
            $"after the hold the queue still counts {Repr(depth)}; every delivered event was already received and deleted");
        return arrived;
    }

    /// <summary>Every envelope one long poll returns, deleted once read.</summary>
    private static async Task<List<JsonObject>> Take(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        if (msgs.Count > 0)
        {
            await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. msgs.Select((m, i) => new DeleteMessageBatchRequestEntry { Id = i.ToString(CultureInfo.InvariantCulture), ReceiptHandle = m.ReceiptHandle })],
            });
        }

        return [.. msgs.Select(m => Parse(m.Body))];
    }

    /// <summary>Python <c>==</c> on two loaded JSON values (key order ignored, 1 == 1.0, true == 1).</summary>
    public static bool PyEqual(JsonNode? a, JsonNode? b)
    {
        switch (a, b)
        {
            case (null, null):
                return true;
            case (JsonObject oa, JsonObject ob):
                return oa.Count == ob.Count && oa.All(kv => ob.ContainsKey(kv.Key) && PyEqual(kv.Value, ob[kv.Key]));
            case (JsonArray aa, JsonArray ab):
                return aa.Count == ab.Count && aa.Zip(ab).All(p => PyEqual(p.First, p.Second));
            case (JsonValue va, JsonValue vb):
                return JsonNode.DeepEquals(va, vb) || (Number(va) is { } x && Number(vb) is { } y && x == y);
            default:
                return false;
        }
    }

    private static double? Number(JsonValue v) => v.GetValueKind() switch
    {
        System.Text.Json.JsonValueKind.True => 1,
        System.Text.Json.JsonValueKind.False => 0,
        System.Text.Json.JsonValueKind.Number => double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture),
        _ => null,
    };
}
