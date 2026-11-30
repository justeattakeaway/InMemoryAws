// Translated from behavioral/events__sqs/check_remove_targets_oversized_id_rejected_and_target_keeps_delivering.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.remove-targets-oversized-id-rejected-and-target-keeps-delivering</summary>
[Category("AwsEvaluationSuite")]
public sealed class RemoveTargetsOversizedIdRejectedAndTargetKeepsDelivering
{
    private const string Check = "remove-targets-oversized-id-rejected-and-target-keeps-delivering";
    private const string Source = "sim2real.target.bounds";

    // The message AWS gives for any target id outside the TargetId constraints, listing all three.
    private const string IdsConstraint =
        "Member must satisfy constraint: [Member must have length less than or equal to 64, " +
        "Member must have length greater than or equal to 1, " +
        @"Member must satisfy regular expression pattern: [\.\-_A-Za-z0-9]+]";

    /// <summary>
    /// RemoveTargets refuses a 65-character target id and leaves the 64-character target wired:
    /// the rule still lists it and still delivers to its queue, until the exact id removes it.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.remove-targets-oversized-id-rejected-and-target-keeps-delivering")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var queue = FidelityContext.UniqueName("sim2real-xsvc-evq-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var bus = FidelityContext.UniqueName("sim2real-xsvc-evbus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var rule = FidelityContext.UniqueName("sim2real-xsvc-evrule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.ENABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        // A target id at the 64-character maximum, built from characters the id pattern allows.
        var targetId = (FidelityContext.UniqueName("sim2real-tid-") + "-" + new string('k', 64))[..64];
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = targetId, Arn = queueArn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [targetId] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"PutTargets of a 64-character id failed: {FailedTargets(put)}");

        var firstId = await Publish(events, bus, "before-refusal");
        var first = await AwaitMarker(ctx, url, "before-refusal");
        Ensure((string?)first["id"] == firstId, $"the queue received event id {Repr(first["id"])}, not the one PutEvents returned {Repr(firstId)}");

        var oversized = targetId + "x";
        var got = await Refusal(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [oversized] }));
        Ensure(
            got == ("ValidationException", $"1 validation error detected: Value '[{oversized}]' at 'ids' failed to satisfy constraint: {IdsConstraint}"),
            $"RemoveTargets with a 65-character id answered {Repr(got)}");

        var listed = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        Ensure(
            listed.Select(t => (t.Id, t.Arn)).SequenceEqual([(targetId, queueArn)]),
            $"after the refused removal the rule lists {Repr(listed.Select(t => t.Id).ToList())}, expected only its 64-character target");

        var secondId = await Publish(events, bus, "after-refusal");
        var second = await AwaitMarker(ctx, url, "after-refusal");
        Ensure((string?)second["id"] == secondId, $"the queue received event id {Repr(second["id"])} after the refusal, expected {Repr(secondId)}");

        var removed = await events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [targetId] });
        Ensure(
            removed.FailedEntryCount == 0 && removed.FailedEntries is { Count: 0 },
            $"RemoveTargets with the exact 64-character id reported {Repr(removed.FailedEntryCount)} {Repr(removed.FailedEntries?.Select(e => e.TargetId).ToList())}");
        var remaining = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        Ensure(remaining.Count == 0, $"after removing its only target the rule lists {Repr(remaining.Select(t => t.Id).ToList())}");
    }

    /// <summary>Send one event carrying <paramref name="marker"/> to <paramref name="bus"/> and return the EventId AWS assigned.</summary>
    private static async Task<string> Publish(AmazonEventBridgeClient events, string bus, string marker)
    {
        var resp = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "bounds-probe", Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(resp.FailedEntryCount == 0, $"PutEvents reported a failed entry: {EntriesRepr(resp)}");
        return resp.Entries[0].EventId;
    }

    /// <summary>Receive from <paramref name="url"/> until the event carrying <paramref name="marker"/> arrives; raise when the budget ends.</summary>
    private static async Task<JsonObject> AwaitMarker(FidelityContext ctx, string url, string marker, double budgetS = 120.0)
    {
        var sqs = ctx.Sqs;
        var clock = FidelityTime.StartNew();
        var seen = new List<string?>();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 10 })).Messages ?? [];
            foreach (var m in msgs)
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                var body = Parse(m.Body);
                var got = body["detail"]?["marker"]?.GetValue<string>();
                seen.Add(got);
                if (got == marker)
                {
                    return body;
                }
            }
        }

        throw Fail($"event {Repr(marker)} never reached the queue in {Repr(budgetS)}s; saw {Repr(seen)}");
    }
}
