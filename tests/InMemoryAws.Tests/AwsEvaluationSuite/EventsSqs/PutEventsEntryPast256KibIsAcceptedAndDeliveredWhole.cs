// Translated from behavioral/events__sqs/check_put_events_entry_past_256_kib_is_accepted_and_delivered_whole.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-entry-past-256-kib-is-accepted-and-delivered-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class PutEventsEntryPast256KibIsAcceptedAndDeliveredWhole
{
    private const string Check = "put-events-entry-past-256-kib-is-accepted-and-delivered-whole";
    private const int Kib256 = 262144;
    private const int Mib = 1048576;
    private const double RouteWaitS = 120.0;

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>An entry whose Source, DetailType and Detail weigh <paramref name="weight"/> UTF-8 bytes together.</summary>
    private static PutEventsRequestEntry EntryOf(string bus, string source, string kind, int weight, string mark)
    {
        var empty = $"{{\"mark\":\"{mark}\",\"fill\":\"\"}}";
        var fill = weight - source.Length - kind.Length - empty.Length;
        var detail = $"{{\"mark\":\"{mark}\",\"fill\":\"{new string('k', fill)}\"}}";
        return new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = kind, Detail = detail };
    }

    /// <summary>
    /// PutEvents accepts an entry of exactly 256 KiB and one a byte larger, and a rule delivers
    /// each to its target with the Detail intact: 256 KiB is no limit on an entry.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-entry-past-256-kib-is-accepted-and-delivered-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-behav-kibbus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-kibq-"),
            Attributes = new() { ["MaximumMessageSize"] = Mib.ToString(CultureInfo.InvariantCulture) },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var source = FidelityContext.UniqueName("sim2real.kib.");
        var rule = FidelityContext.UniqueName("sim2real-behav-kibrule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.ENABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(source) }),
        })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "kib-q", Arn = queueArn }] });
        ctx.OnCleanup(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["kib-q"] }));
        Ensure(added.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(added)}");

        // A rule just created can miss its first events; send a small one until it arrives.
        var warm = FidelityContext.UniqueName("warm-");
        var deadline = FidelityTime.StartNew();
        var inbox = new List<JsonObject>();
        while (!inbox.Any(b => Mark(b) == warm))
        {
            Ensure(deadline.Elapsed.TotalSeconds < RouteWaitS, $"the rule routed nothing within {Repr(RouteWaitS)}s");
            await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = "warm", Detail = Dumps(new JsonObject { ["mark"] = warm }) }],
            });
            var window = FidelityTime.StartNew();
            while (window.Elapsed.TotalSeconds < 10.0 && !inbox.Any(b => Mark(b) == warm))
            {
                inbox.AddRange(await Pull(ctx, url));
            }
        }

        var sent = new Dictionary<string, JsonNode?>();
        var ids = new Dictionary<string, string>();
        foreach (var (label, weight) in new[] { ("at", Kib256), ("past", Kib256 + 1) })
        {
            var entry = EntryOf(bus, source, label, weight, FidelityContext.UniqueName($"{label}-"));
            var size = new[] { entry.Source, entry.DetailType, entry.Detail }.Sum(Encoding.UTF8.GetByteCount);
            Ensure(size == weight, $"the {label} entry weighs {size} bytes, intended {weight}");
            var answer = await events.PutEventsAsync(new PutEventsRequest { Entries = [entry] });
            var eventId = answer.Entries[0].EventId ?? "None";
            Ensure(
                answer.FailedEntryCount == 0 && Uuid().IsMatch(eventId),
                $"an entry of {weight} bytes must be accepted with a UUID EventId, got {EntriesRepr(answer)}");
            sent[label] = JsonNode.Parse(entry.Detail);
            ids[label] = eventId;
        }

        deadline = FidelityTime.StartNew();
        var arrived = new Dictionary<string, JsonObject>();
        while (!arrived.Keys.ToHashSet().SetEquals(ids.Keys))
        {
            Ensure(deadline.Elapsed.TotalSeconds < RouteWaitS, $"only {Repr(Sorted(arrived.Keys))} of the accepted entries reached the queue within {Repr(RouteWaitS)}s");
            foreach (var body in await Pull(ctx, url))
            {
                if (ids.ContainsValue(body["id"]!.GetValue<string>()))
                {
                    arrived[body["detail-type"]!.GetValue<string>()] = body;
                }
            }
        }

        foreach (var label in new[] { "at", "past" })
        {
            var body = arrived[label];
            var head = (body["id"]!.GetValue<string>(), body["source"]!.GetValue<string>());
            Ensure(head == (ids[label], source), $"the {label} event arrived as id {Repr(head.Item1)} from {Repr(head.Item2)}");
            Ensure(
                PyEqual(body["detail"], sent[label]),
                $"the {label} event's Detail was altered in delivery: sent {sent[label]!["fill"]!.GetValue<string>().Length} " +
                $"fill bytes, received {(body["detail"]?["fill"] is JsonValue f && f.TryGetValue<string>(out var s) ? s.Length : 0)}");
        }
    }

    private static string? Mark(JsonObject body) => body["detail"]?["mark"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>One receive; every message returned is deleted and its body parsed.</summary>
    private static async Task<List<JsonObject>> Pull(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        foreach (var m in got)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return [.. got.Select(m => Parse(m.Body))];
    }
}
