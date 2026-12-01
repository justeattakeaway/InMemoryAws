// Translated from behavioral/events__sqs/check_new_queue_has_no_policy_until_a_rule_scoped_one_admits_delivery.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.new-queue-has-no-policy-until-a-rule-scoped-one-admits-delivery</summary>
[Category("AwsEvaluationSuite")]
public sealed class NewQueueHasNoPolicyUntilARuleScopedOneAdmitsDelivery
{
    private const string Check = "new-queue-has-no-policy-until-a-rule-scoped-one-admits-delivery";
    private const string Source = "sim2real.queue.policy";

    /// <summary>
    /// A freshly created queue carries no resource policy, and a rule's events reach it once a
    /// policy admitting events.amazonaws.com for exactly that rule's ARN is set and read back intact.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.new-queue-has-no-policy-until-a-rule-scoped-one-admits-delivery")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-xsvc-qp-bus-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-qp-rule-");
        var queue = FidelityContext.UniqueName("sim2real-xsvc-qp-q-");

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));

        var every = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["All"] })).Attributes ?? [];
        Ensure(every.ContainsKey("QueueArn"), $"All attributes of the new queue lack QueueArn: {Repr(Sorted(every.Keys))}");
        Ensure(!every.ContainsKey("Policy"), $"a new queue already reports a Policy: {Repr(every.GetValueOrDefault("Policy"))}");
        var asked = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes;
        Ensure(asked is null || !asked.ContainsKey("Policy"), $"asking a new queue for Policy alone returned {Repr(asked)}");
        var queueArn = every["QueueArn"];

        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "RuleDeliveryOnly",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } },
            }),
        };
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = Dumps(policy) } });
        var stored = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes;
        Ensure(PyEqual(JsonNode.Parse(stored["Policy"]), policy), $"the queue policy read back as {Repr(stored["Policy"])}, not the document that was set");

        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "own-queue", Arn = queueArn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["own-queue"] }), NotFound));

        var marker = FidelityContext.UniqueName("m-");
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "PolicyProbe", Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents failed: {EntriesRepr(sent)}");
        var eventId = sent.Entries[0].EventId;

        var seen = await AwaitMarker(ctx, url, marker);
        var ours = seen.Where(b => MarkerOf(b) == marker).ToList();
        var ids = ours.Select(b => b["id"]?.GetValue<string>()).ToList();
        Ensure(ids.SequenceEqual([eventId]), $"delivered event ids {Repr(ids)}, expected only the sent {Repr(eventId)}");
        Ensure(
            ours[0]["source"]?.GetValue<string>() == Source && ours[0]["detail-type"]?.GetValue<string>() == "PolicyProbe",
            $"delivered envelope source/detail-type were {Repr(ours[0]["source"])}/{Repr(ours[0]["detail-type"])}");
        Ensure(ours[0]["resources"] is JsonArray { Count: 0 }, $"delivered resources were {Repr(ours[0]["resources"])}, expected []");
    }

    private static string? MarkerOf(JsonObject body) => body["detail"] is JsonObject d && d["marker"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Receive from <paramref name="url"/> until a body whose detail.marker is <paramref name="marker"/> arrives; return all seen.</summary>
    private static async Task<List<JsonObject>> AwaitMarker(FidelityContext ctx, string url, string marker, double budgetS = 120.0)
    {
        var sqs = ctx.Sqs;
        var clock = FidelityTime.StartNew();
        var seen = new List<JsonObject>();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            foreach (var msg in got.Messages ?? [])
            {
                seen.Add(Parse(msg.Body));
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }

            if (seen.Any(b => MarkerOf(b) == marker))
            {
                return seen;
            }
        }

        throw Fail($"no event with marker {Repr(marker)} reached the queue in {Repr(budgetS)}s; got {Repr(seen)}");
    }
}
