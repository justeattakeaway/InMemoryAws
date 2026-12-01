// Translated from behavioral/events__sqs/check_put_events_entry_naming_an_absent_bus_is_accepted_with_an_event_id_and_creates_no_bus.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-entry-naming-an-absent-bus-is-accepted-with-an-event-id-and-creates-no-bus</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsEntryNamingAnAbsentBusIsAcceptedWithAnEventIdAndCreatesNoBus
{
    private const string Source = "sim2real.absent-bus";
    private const string DetailType = "StockCounted";

    private static PutEventsRequestEntry Entry(string bus, string marker) => new()
    {
        EventBusName = bus,
        Source = Source,
        DetailType = DetailType,
        Detail = Dumps(new JsonObject { ["marker"] = marker }),
    };

    /// <summary>Each response entry as 'ok' or its (ErrorCode, ErrorMessage).</summary>
    private static List<object> Rows(PutEventsResponse resp) =>
        [.. resp.Entries.Select(e => e.ErrorCode is not null ? (object)(e.ErrorCode, e.ErrorMessage ?? "") : "ok")];

    private static bool AllOk(List<object> rows, int count) => rows.Count == count && rows.All(r => r is "ok");

    /// <summary>
    /// PutEvents accepts an entry naming a bus that was never created and gives it its own EventId,
    /// while the bus still reads as not found and the batch's live-bus entry is delivered.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-entry-naming-an-absent-bus-is-accepted-with-an-event-id-and-creates-no-bus")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var live = FidelityContext.UniqueName("sim2real-behav-present-");
        var absent = FidelityContext.UniqueName("sim2real-behav-absent-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = live, Tags = Tags("absent-bus") });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = live }), NotFound));

        var rule = FidelityContext.UniqueName("sim2real-behav-present-r-");
        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source), ["detail-type"] = new JsonArray(DetailType) });
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = live, EventPattern = pattern })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = live, Force = true }), NotFound));
        var queue = FidelityContext.UniqueName("sim2real-behav-present-q-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = "absent-bus" } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = live, Targets = [new Target { Id = "q", Arn = queueArn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = live, Ids = ["q"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"PutTargets refused the queue: {FailedTargets(put)}");

        // Positive control: the live bus alone delivers. A just-created rule may miss its first
        // event, so a fresh marker is sent every 10 s until one arrives.
        var seen = new HashSet<string?>();
        var sent = new List<string>();
        var timeoutS = BudgetSeconds(ctx, 120.0);
        var clock = FidelityTime.StartNew();
        var deadline = timeoutS;
        var lastSend = -1e9;
        while (!seen.Overlaps(sent))
        {
            if (clock.Elapsed.TotalSeconds - lastSend >= 10.0)
            {
                sent.Add($"control-{sent.Count}");
                var lone = await events.PutEventsAsync(new PutEventsRequest { Entries = [Entry(live, sent[^1])] });
                Ensure(AllOk(Rows(lone), 1), $"the live-bus entry alone was refused: {Repr(Rows(lone))}");
                lastSend = clock.Elapsed.TotalSeconds;
            }

            seen.UnionWith(await Drain(ctx, url));
            var expired = clock.Elapsed.TotalSeconds >= deadline;
            if (expired && timeoutS < 120.0)
            {
                throw new TimeoutException("control markers never reached the queue: the run budget ended first; not graded");
            }

            Ensure(!expired, $"control markers {Repr(sent)} never reached the queue");
        }

        var mixed = await events.PutEventsAsync(new PutEventsRequest { Entries = [Entry(live, "mixed"), Entry(absent, "mixed")] });
        var got = (mixed.FailedEntryCount, Rows(mixed));
        Ensure(mixed.FailedEntryCount == 0 && AllOk(got.Item2, 2), $"both entries of the mixed batch are accepted, got FailedEntryCount and rows {Repr(got)}");
        var ids = mixed.Entries.Select(e => e.EventId).ToList();
        Ensure(
            ids.All(i => !string.IsNullOrEmpty(i)) && ids[0] != ids[1],
            $"each accepted entry carries its own EventId; present={Repr(ids.Select(i => !string.IsNullOrEmpty(i)).ToList())} distinct={Repr(ids.Distinct().Count() == ids.Count)}");

        var found = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = live });
        Ensure(found.Name == live, $"DescribeEventBus on the live bus named {Repr(found.Name)}");

        var (code, message) = await Refusal(() => events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = absent }));
        var gotBus = (code, (message ?? "").Replace(absent, "<bus>", StringComparison.Ordinal));
        var wantBus = ("ResourceNotFoundException", "Event bus <bus> does not exist.");
        Ensure(gotBus == wantBus, $"accepting the entry must not create the bus: DescribeEventBus gave {Repr(gotBus)}, expected {Repr(wantBus)}");

        var arrived = new List<string?>();
        var mixedTimeoutS = BudgetSeconds(ctx, 120.0);
        var mixedClock = FidelityTime.StartNew();
        while (!arrived.Contains("mixed"))
        {
            arrived.AddRange(await Drain(ctx, url));
            var expired = mixedClock.Elapsed.TotalSeconds >= mixedTimeoutS;
            if (expired && mixedTimeoutS < 120.0)
            {
                throw new TimeoutException("the accepted live-bus entry of the mixed batch was never delivered: the run budget ended first; not graded");
            }

            Ensure(!expired, $"the accepted live-bus entry of the mixed batch was never delivered; saw {Repr(arrived)}");
        }
    }

    /// <summary><paramref name="wanted"/> seconds, cut to the time left minus a cleanup margin, never under half of it.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double wanted)
    {
        var left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(wanted, Math.Max(left - 60.0, left / 2)));
    }

    /// <summary>Receive and delete what the queue holds now; return the <c>detail.marker</c> of each event.</summary>
    private static async Task<List<string?>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var markers = new List<string?>();
        foreach (var msg in resp.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            markers.Add(JsonNode.Parse(msg.Body)?["detail"]?["marker"]?.GetValue<string>());
        }

        return markers;
    }
}
