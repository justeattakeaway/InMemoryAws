// Translated from behavioral/events__sqs/check_events_null_matcher_on_a_leaf_inside_an_array_of_objects_delivers_when_any_element_holds_null.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-null-matcher-on-a-leaf-inside-an-array-of-objects-delivers-when-any-element-holds-null</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsNullMatcherOnALeafInsideAnArrayOfObjectsDeliversWhenAnyElementHoldsNull
{
    private const string Check = "events-null-matcher-on-a-leaf-inside-an-array-of-objects-delivers-when-any-element-holds-null";
    private const string DetailType = "Invoice Lines Priced";

    // detail.lines is a list of objects; the matcher names the leaf every object may carry.
    private const string Matcher = """{"lines": {"discount": [null]}}""";

    private static readonly (string Case, string Body)[] Details =
    [
        ("second-of-two-null", """{"lines": [{"discount": 5}, {"discount": null}]}"""),
        ("only-element-null", """{"lines": [{"discount": null}]}"""),
        ("null-beside-absent", """{"lines": [{"sku": "a-1"}, {"discount": null}]}"""),
        ("none-null", """{"lines": [{"discount": 5}, {"discount": "null"}]}"""),
        ("leaf-absent-everywhere", """{"lines": [{"sku": "a-1"}, {}]}"""),
        ("empty-list", """{"lines": []}"""),
        ("false-and-zero", """{"lines": [{"discount": false}, {"discount": 0}]}"""),
    ];

    private static readonly HashSet<string> Expected = ["second-of-two-null", "only-element-null", "null-beside-absent"];

    /// <summary>
    /// A [null] matcher on a leaf of the objects in a list delivers an event when any one object holds
    /// null there, whatever its siblings hold; a list with no null leaf, an empty list, false or 0 does not.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-null-values.html
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-arrays.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-null-matcher-on-a-leaf-inside-an-array-of-objects-delivers-when-any-element-holds-null")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (events, sqs) = (ctx.Events, ctx.Sqs);
        var source = FidelityContext.UniqueName("sim2real-xsvc-src-");
        var bus = FidelityContext.UniqueName("sim2real-xsvc-bus-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-rule-");
        var queue = FidelityContext.UniqueName("sim2real-xsvc-q-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var pattern = new JsonObject { ["source"] = new JsonArray(source), ["detail-type"] = new JsonArray(DetailType), ["detail"] = Parse(Matcher) };
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "lines", Arn = queueArn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed entries: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["lines"] }), NotFound));
        var entries = Details.Select(d => new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = DetailType, Detail = Dumps(Detail(d.Case)) }).ToList();

        var seen = new Dictionary<string, JsonNode>();
        var sends = 0;
        var clock = FidelityTime.StartNew();
        var lastSend = 0.0;
        var deadline = clock.Elapsed.TotalSeconds + 180;

        // A rule just written can miss the first events sent to it, so the batch is re-sent a few times
        // until every expected event has arrived.
        while (!Expected.IsSubsetOf(seen.Keys))
        {
            if (sends < 5 && (sends == 0 || clock.Elapsed.TotalSeconds - lastSend > 30))
            {
                var @out = await events.PutEventsAsync(new PutEventsRequest { Entries = entries });
                Ensure(@out.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(@out)}");
                sends++;
                lastSend = clock.Elapsed.TotalSeconds;
            }

            foreach (var env in await Receive(ctx, url))
            {
                seen[env["detail"]!["case"]!.GetValue<string>()] = env;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"after {sends} sends only {Repr(Sorted(seen.Keys))} arrived; expected {Repr(Sorted(Expected))}");
            }
        }

        var latency = clock.Elapsed.TotalSeconds - lastSend;

        // Hold the queue open for three times the measured delivery latency, so a late copy of an
        // event the matcher must withhold is still caught.
        var holdUntil = clock.Elapsed.TotalSeconds + Math.Max(10.0, 3 * latency);
        while (clock.Elapsed.TotalSeconds < holdUntil)
        {
            foreach (var env in await Receive(ctx, url))
            {
                seen[env["detail"]!["case"]!.GetValue<string>()] = env;
            }
        }

        Ensure(
            seen.Keys.ToHashSet().SetEquals(Expected),
            $"the [null] matcher delivered {Repr(Sorted(seen.Keys))}; expected exactly {Repr(Sorted(Expected))}");
        foreach (var @case in Sorted(Expected))
        {
            var env = seen[@case];
            Ensure(EventsCaseSink.PyEqual(env["detail"], Detail(@case)), $"{@case}: the delivered detail differs from what was put: {Repr(env["detail"])}");
            var head = (env["source"]?.GetValue<string>(), env["detail-type"]?.GetValue<string>());
            Ensure(
                head == (source, DetailType),
                $"{@case}: delivered under source/detail-type {Repr(env["source"])}/{Repr(env["detail-type"])}");
        }
    }

    /// <summary><c>{"case": case, **_DETAILS[case]}</c>.</summary>
    private static JsonObject Detail(string @case)
    {
        var detail = new JsonObject { ["case"] = @case };
        foreach (var (key, value) in Parse(Details.First(d => d.Case == @case).Body))
        {
            detail[key] = value?.DeepClone();
        }

        return detail;
    }

    /// <summary>One short poll of the queue; deletes and returns the event envelopes it read.</summary>
    private static async Task<List<JsonNode>> Receive(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        var @out = new List<JsonNode>();
        foreach (var msg in got.Messages ?? [])
        {
            @out.Add(JsonNode.Parse(msg.Body)!);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        return @out;
    }
}
