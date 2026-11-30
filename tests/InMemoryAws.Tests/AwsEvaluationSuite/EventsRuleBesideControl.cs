using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.2's <c>events__sqs/check_events_rule_*</c> checks share (anything-but list, cidr
/// list, equals-ignore-case, prefix; each Python file carries its own copy): a bus with a source-only
/// "control" rule and a "test" rule (the source plus the matcher), both aimed at one queue through an
/// InputTransformer that labels each delivery with its rule and the event's case. TestEventPattern
/// judges every case first; a warm-up through the control rule measures the delivery latency, then
/// every case rides one PutEvents, and the control rule delivering every case is the barrier for the
/// test rule's absences.
/// </summary>
public static class EventsRuleBesideControl
{
    /// <summary>One case: its label, the detail fields beside the label (a JSON object), and whether the matcher accepts it.</summary>
    public sealed record Case(string Label, string Fields, bool Want);

    /// <summary>
    /// What a check varies: <c>{slug}</c> names the bus (<c>sim2real-xsvc-{slug}-</c>) and queue
    /// (<c>sim2real-xsvc-{slug}-q-</c>), <paramref name="SourcePrefix"/> the source, and
    /// <paramref name="RuleNoun"/> opens the delivery mismatch (<c>"{noun} delivered ..."</c>).
    /// </summary>
    public sealed record Spec(
        string Check,
        string Slug,
        string SourcePrefix,
        string DetailType,
        JsonObject Matcher,
        IReadOnlyList<Case> Cases,
        string RuleNoun = "rule");

    private const string DetailId = "6f1e2d3c-0000-4000-8000-00000000abcd";

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName($"sim2real-xsvc-{spec.Slug}-");
        var source = FidelityContext.UniqueName(spec.SourcePrefix);
        var tags = Tags(spec.Check);

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName($"sim2real-xsvc-{spec.Slug}-q-"),
            Tags = new() { ["sim2real"] = spec.Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = tags });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var test = new JsonObject { ["source"] = new JsonArray(source) };
        foreach (var (key, value) in spec.Matcher)
        {
            test[key] = value?.DeepClone();
        }

        var patterns = new (string Role, JsonObject Pattern)[] { ("control", new JsonObject { ["source"] = new JsonArray(source) }), ("test", test) };
        var ruleArns = new List<string>();
        foreach (var (role, pattern) in patterns)
        {
            var name = $"{bus}-{role}";
            ruleArns.Add((await events.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, Tags = tags, EventPattern = Dumps(pattern) })).RuleArn);
            ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        }

        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new()
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = queueArn,
                        ["Condition"] = new JsonObject
                        {
                            ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = new JsonArray([.. Sorted(ruleArns).Select(a => (JsonNode)a)]) },
                        },
                    }),
                }),
            },
        });

        foreach (var (role, _) in patterns)
        {
            var name = $"{bus}-{role}";
            var resp = await events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = name,
                EventBusName = bus,
                Targets =
                [
                    new Target
                    {
                        Id = "queue",
                        Arn = queueArn,
                        InputTransformer = new InputTransformer
                        {
                            InputPathsMap = new() { ["case"] = "$.detail.case" },
                            InputTemplate = "{\"rule\": \"" + role + "\", \"case\": <case>}",
                        },
                    },
                ],
            });
            Ensure(resp.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(resp)}");
            ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = ["queue"] }), NotFound));
        }

        var verdicts = new Dictionary<string, bool?>();
        foreach (var @case in spec.Cases)
        {
            var @event = new JsonObject
            {
                ["id"] = DetailId,
                ["version"] = "0",
                ["detail-type"] = spec.DetailType,
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2026-01-01T00:00:00Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
                ["detail"] = Detail(@case),
            };
            verdicts[@case.Label] = (await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(test), Event = Dumps(@event) })).Result;
        }

        var expected = spec.Cases.Where(c => c.Want).Select(c => c.Label).ToHashSet();
        var tepWrong = verdicts.Where(kv => kv.Value != expected.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        Ensure(tepWrong.Count == 0, $"TestEventPattern disagreed with the documented match: {Repr(tepWrong)}");

        // A warm-up event through the control rule proves the wiring and measures delivery latency.
        var seen = new List<JsonObject>();
        var started = FidelityTime.StartNew();
        var put = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { Source = source, DetailType = spec.DetailType, EventBusName = bus, Detail = Dumps(new JsonObject { ["case"] = "warm-up" }) }],
        });
        Ensure(put.FailedEntryCount == 0, $"PutEvents refused the warm-up: {EntriesRepr(put)}");
        while (!seen.Any(m => CaseOf(m) == "warm-up"))
        {
            if (started.Elapsed > TimeSpan.FromSeconds(150))
            {
                throw Fail($"warm-up never reached the queue; saw {Repr(seen)}");
            }

            seen.AddRange(await Drain(ctx, url));
        }

        var latency = started.Elapsed;

        put = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. spec.Cases.Select(c => new PutEventsRequestEntry { Source = source, DetailType = spec.DetailType, EventBusName = bus, Detail = Dumps(Detail(c)) })],
        });
        Ensure(put.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(put)}");

        seen = [];
        var all = spec.Cases.Select(c => c.Label).ToHashSet();
        var waited = FidelityTime.StartNew();
        while (!all.IsSubsetOf(seen.Where(m => RuleOf(m) == "control").Select(m => CaseOf(m) ?? "")))
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(150))
            {
                throw Fail($"the match-all control did not deliver every event; saw {Repr(seen)}");
            }

            seen.AddRange(await Drain(ctx, url));
        }

        // Hold for a window sized from the measured latency so a late test-rule delivery is seen.
        var window = FidelityTime.StartNew();
        var windowLength = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency.TotalSeconds));
        while (window.Elapsed < windowLength)
        {
            seen.AddRange(await Drain(ctx, url));
        }

        var delivered = seen.Where(m => RuleOf(m) == "test").Select(m => CaseOf(m)!).ToHashSet();
        Ensure(
            delivered.SetEquals(expected),
            $"{spec.RuleNoun} delivered {Repr(Sorted(delivered))}, expected exactly {Repr(Sorted(expected))}");
        var unknown = seen.Where(m => RuleOf(m) is not ("control" or "test")).ToList();
        Ensure(unknown.Count == 0, $"queue held messages from neither rule: {Repr(unknown)}");

        // The queue itself must also read empty once every delivery was consumed: its counters
        // settle to zero and a final long-poll receive returns nothing.
        var counts = await QueueCounts(ctx, url);
        var settle = FidelityTime.StartNew();
        while (counts != (0, 0) && settle.Elapsed < TimeSpan.FromSeconds(60))
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            counts = await QueueCounts(ctx, url);
        }

        Ensure(counts == (0, 0), $"queue still counts (visible, in flight) = {Repr(counts)} after the window");
        var late = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        var lateBodies = late.Select(m => JsonNode.Parse(m.Body)).ToList();
        Ensure(lateBodies.Count == 0, $"a final receive still found messages: {Repr(lateBodies)}");
    }

    /// <summary><c>{"case": case, **fields}</c>.</summary>
    private static JsonObject Detail(Case @case)
    {
        var detail = new JsonObject { ["case"] = @case.Label };
        foreach (var (key, value) in Parse(@case.Fields))
        {
            detail[key] = value?.DeepClone();
        }

        return detail;
    }

    private static string? RuleOf(JsonObject message) => message["rule"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? CaseOf(JsonObject message) => message["case"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>One short receive; every message read is deleted and returned parsed.</summary>
    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [];
        var output = new List<JsonObject>();
        foreach (var m in got)
        {
            output.Add(Parse(m.Body));
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return output;
    }

    /// <summary>The queue's own visible and in-flight message counts.</summary>
    private static async Task<(int, int)> QueueCounts(FidelityContext ctx, string url)
    {
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], System.Globalization.CultureInfo.InvariantCulture));
    }
}
