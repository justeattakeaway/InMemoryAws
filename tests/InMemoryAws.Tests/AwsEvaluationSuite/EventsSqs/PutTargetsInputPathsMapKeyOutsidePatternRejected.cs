// Translated from behavioral/events__sqs/check_put_targets_input_paths_map_key_outside_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-targets-input-paths-map-key-outside-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsInputPathsMapKeyOutsidePatternRejected
{
    private const string Check = "put-targets-input-paths-map-key-outside-pattern-rejected";
    private const string Source = "sim2real.transform.keys";

    /// <summary>
    /// An InputPathsMap key holding a character outside [A-Za-z0-9_-] is refused and adds no target,
    /// while a key using underscore and hyphen is stored and fills the template of the delivered event.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-targets-input-paths-map-key-outside-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-xsvc-keys-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-keys-rule-");
        var queue = FidelityContext.UniqueName("sim2real-xsvc-keys-q-");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        const string badKey = "order.id";
        var (code, message) = await Refusal(() => events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets =
            [
                new Target
                {
                    Id = "dotted",
                    Arn = queueArn,
                    InputTransformer = new InputTransformer { InputPathsMap = new() { [badKey] = "$.detail.order.id" }, InputTemplate = "{\"ref\": <order.id>}" },
                },
            ],
        }));
        const string expected =
            "1 validation error detected: Value '{order.id=$.detail.order.id}' at " +
            "'targets.1.member.inputTransformer.inputPathsMap' failed to satisfy constraint: " +
            "Map keys must satisfy constraint: [Member must have length less than or equal to 256, " +
            "Member must have length greater than or equal to 1, " +
            "Member must satisfy regular expression pattern: [A-Za-z0-9\\_\\-]+]";
        Ensure(
            (code, message) == ("ValidationException", expected),
            $"a dotted InputPathsMap key gave {Repr((code, message))}, expected ValidationException {Repr(expected)}");
        var left = await TargetIds(ctx, rule, bus);
        Ensure(left.Count == 0, $"the refused PutTargets left targets {Repr(left)} on the rule");

        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["legal"] }), NotFound));
        const string goodKey = "order_id-1";
        var added = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets =
            [
                new Target
                {
                    Id = "legal",
                    Arn = queueArn,
                    InputTransformer = new InputTransformer
                    {
                        InputPathsMap = new() { [goodKey] = "$.detail.order.id", ["st"] = "$.detail.order.state" },
                        InputTemplate = "{\"ref\": <order_id-1>, \"phase\": <st>}",
                    },
                },
            ],
        });
        Ensure(added.FailedEntryCount == 0, $"the legal key was refused: {FailedTargets(added)}");

        // A new target may be listed late; poll until it converges.
        var clock = FidelityTime.StartNew();
        var stored = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        while (stored.Count == 0 && clock.Elapsed.TotalSeconds < 60)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            stored = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        }

        Ensure(stored.Select(t => t.Id).SequenceEqual(["legal"]), $"targets after the legal put: {Repr(stored.Select(t => t.Id).ToList())}");
        var paths = stored[0].InputTransformer?.InputPathsMap ?? [];
        Ensure(
            paths.Count == 2 && paths.GetValueOrDefault(goodKey) == "$.detail.order.id" && paths.GetValueOrDefault("st") == "$.detail.order.state",
            $"stored InputPathsMap is {Repr(paths)}");

        var marker = FidelityContext.UniqueName("ord-");
        var body = await Deliver(ctx, url, bus, marker);
        Ensure(PyEqual(JsonNode.Parse(body), new JsonObject { ["ref"] = marker, ["phase"] = "packed" }), $"the delivered body {Repr(body)} is not the template filled from the event");
    }

    /// <summary>Send one event carrying <paramref name="marker"/> until a body arrives in the queue; resends bound rule warm-up.</summary>
    private static async Task<string> Deliver(FidelityContext ctx, string url, string bus, string marker)
    {
        var entry = new PutEventsRequestEntry
        {
            Source = Source,
            DetailType = "key-probe",
            Detail = Dumps(new JsonObject { ["order"] = new JsonObject { ["id"] = marker, ["state"] = "packed" } }),
            EventBusName = bus,
        };
        for (var i = 0; i < 8; i++)
        {
            var sent = await ctx.Events.PutEventsAsync(new PutEventsRequest { Entries = [entry] });
            Ensure(sent.FailedEntryCount == 0, $"PutEvents failed an entry: {EntriesRepr(sent)}");
            var deadline = FidelityTime.StartNew();
            while (deadline.Elapsed.TotalSeconds < 15)
            {
                var got = await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
                foreach (var m in got.Messages ?? [])
                {
                    await ctx.Sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                    return m.Body;
                }
            }
        }

        throw Fail("no transformed event reached the queue after 8 sends over 120 s");
    }
}
