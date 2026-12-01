// Translated from behavioral/events__sqs/check_put_events_failed_entry_count_matches_the_entries_the_consumer_never_receives.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-failed-entry-count-matches-the-entries-the-consumer-never-receives</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsFailedEntryCountMatchesTheEntriesTheConsumerNeverReceives
{
    private const string Label = "put-events-failed-count";

    private static readonly Dictionary<string, (string, string)> Errors = new()
    {
        ["malformed"] = ("MalformedDetail", "Detail is malformed."),
        ["no-type"] = ("InvalidArgument", "Parameter DetailType is not valid. Reason: DetailType is a required argument."),
        ["no-source"] = ("InvalidArgument", "Parameter Source is not valid. Reason: Source is a required argument."),
    };

    /// <summary>
    /// FailedEntryCount equals the entries answered with an ErrorCode, and the consumer receives
    /// exactly the other entries, each under the EventId PutEvents returned at its position.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-failed-entry-count-matches-the-entries-the-consumer-never-receives")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var runId = FidelityContext.UniqueName("r-");

        var bus = Cut(FidelityContext.UniqueName("sim2real-xsvc-fcount-"), 64);
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Label) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = Cut(FidelityContext.UniqueName("sim2real-xsvc-fcount-"), 80), Tags = new() { ["sim2real"] = Label } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        // The pattern keys on the run id alone, so it would route a failed entry that carries it.
        var rule = Cut(FidelityContext.UniqueName("sim2real-xsvc-fcount-"), 64);
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            Tags = Tags(Label),
            EventPattern = Dumps(new JsonObject { ["detail"] = new JsonObject { ["run"] = new JsonArray(runId) } }),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "sink", Arn = queueArn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["sink"] }), NotFound));

        string Detail(string tag) => Dumps(new JsonObject { ["run"] = runId, ["tag"] = tag });

        // A rule is not live the instant PutRule returns; prove it delivers before the graded batch.
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var ready = await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = "sim2real.fcount", DetailType = "probe", Detail = Detail("ready") }],
            });
            Ensure(ready.FailedEntryCount == 0, $"readiness entry failed: {EntriesRepr(ready)}");
            var until = FidelityTime.StartNew();
            var tagsSeen = new List<string>();
            while (!tagsSeen.Contains("ready") && until.Elapsed.TotalSeconds < 15)
            {
                tagsSeen.AddRange((await Drain(ctx, url)).Select(Tag));
            }

            if (tagsSeen.Contains("ready"))
            {
                break;
            }

            Ensure(attempt < 7, "the rule never delivered a readiness event in 8 tries");
        }

        while ((await Drain(ctx, url)).Count > 0)
        {
        }

        // Failures sit between successes so a count taken from either end would be off.
        var plan = new (string Tag, PutEventsRequestEntry Entry)[]
        {
            ("ok-1", new PutEventsRequestEntry { Source = "sim2real.fcount", DetailType = "probe", Detail = Detail("ok-1") }),
            ("malformed", new PutEventsRequestEntry { Source = "sim2real.fcount", DetailType = "probe", Detail = "{\"run\": \"" + runId + "\", \"tag\": " }),
            ("ok-2", new PutEventsRequestEntry { Source = "sim2real.fcount", DetailType = "probe", Detail = Detail("ok-2") }),
            ("no-type", new PutEventsRequestEntry { Source = "sim2real.fcount", Detail = Detail("no-type") }),
            ("no-source", new PutEventsRequestEntry { DetailType = "probe", Detail = Detail("no-source") }),
            ("ok-3", new PutEventsRequestEntry { Source = "sim2real.fcount", DetailType = "probe", Detail = Detail("ok-3") }),
        };
        foreach (var (_, entry) in plan)
        {
            entry.EventBusName = bus;
        }

        var started = FidelityTime.StartNew();
        var resp = await events.PutEventsAsync(new PutEventsRequest { Entries = [.. plan.Select(p => p.Entry)] });
        var results = resp.Entries;
        Ensure(results.Count == plan.Length, $"{results.Count} results for {plan.Length} entries");

        var withError = results.Where(r => r.ErrorCode is not null).ToList();
        Ensure(
            resp.FailedEntryCount == withError.Count && withError.Count == 3,
            $"FailedEntryCount {Repr(resp.FailedEntryCount)} with {withError.Count} errored results, expected both 3");
        var eventIds = new Dictionary<string, string>();
        foreach (var ((tag, _), r) in plan.Zip(results))
        {
            if (tag.StartsWith("ok-", StringComparison.Ordinal))
            {
                Ensure(r.EventId is not null && r.ErrorCode is null && r.ErrorMessage is null, $"entry {tag} result was {Repr(EntryRepr(r))}, expected only an EventId");
                eventIds[tag] = r.EventId;
            }
            else
            {
                Ensure((r.ErrorCode, r.ErrorMessage) == Errors[tag], $"entry {tag} result was {Repr(EntryRepr(r))}");
                Ensure(r.EventId is null, $"failed entry {tag} carried an EventId: {Repr(EntryRepr(r))}");
            }
        }

        Ensure(eventIds.Values.Distinct().Count() == 3, $"EventIds are not distinct: {Repr(eventIds)}");

        var got = new Dictionary<string, string>();
        while (!got.Keys.ToHashSet().SetEquals(eventIds.Keys))
        {
            Ensure(started.Elapsed.TotalSeconds < 120, $"the consumer received {Repr(Sorted(got.Keys))} within 120s, expected {Repr(Sorted(eventIds.Keys))}");
            foreach (var env in await Drain(ctx, url))
            {
                got[Tag(env)] = env["id"]!.GetValue<string>();
            }
        }

        var latency = started.Elapsed.TotalSeconds;
        Ensure(
            got.All(kv => eventIds.GetValueOrDefault(kv.Key) == kv.Value),
            $"delivered event ids do not match the EventIds returned per position: {got.Count(kv => kv.Value != eventIds.GetValueOrDefault(kv.Key))} mismatched");

        // Of the entries that failed, two carry the run id, so the rule would deliver them.
        var end = FidelityTime.StartNew();
        var extra = new List<string>();
        while (end.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            extra.AddRange((await Drain(ctx, url)).Select(Tag));
        }

        Ensure(!extra.Any(t => !t.StartsWith("ok-", StringComparison.Ordinal)), $"failed entries reached the consumer: {Repr(extra)}");
    }

    private static string Cut(string s, int length) => s.Length <= length ? s : s[..length];

    private static string Tag(JsonObject env) => env["detail"]!["tag"]!.GetValue<string>();

    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var output = new List<JsonObject>();
        foreach (var m in got.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            output.Add(Parse(m.Body));
        }

        return output;
    }
}
