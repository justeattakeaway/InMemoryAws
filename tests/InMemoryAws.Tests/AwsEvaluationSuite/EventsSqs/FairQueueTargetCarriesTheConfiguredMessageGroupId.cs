// Translated from behavioral/events__sqs/check_fair_queue_target_carries_the_configured_message_group_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.fair-queue-target-carries-the-configured-message-group-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class FairQueueTargetCarriesTheConfiguredMessageGroupId
{
    private const string Check = "fair-queue-target-carries-the-configured-message-group-id";
    private const string Source = "sim2real.fair.group";
    private const string Tenant = "sim2real-tenant-blue";

    /// <summary>
    /// A standard (fair) queue target with SqsParameters.MessageGroupId receives every matched
    /// event tagged with that message group, so the queue's fairness grouping follows the target.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.fair-queue-target-carries-the-configured-message-group-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-xsvc-fair-bus-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-fair-rule-");
        var queue = FidelityContext.UniqueName("sim2real-xsvc-fair-q-");

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "fair-queue", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = Tenant } }],
        });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["fair-queue"] }), NotFound));

        var listed = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        var parameters = listed.Select(t => t.SqsParameters is null ? null : new Dictionary<string, object?> { ["MessageGroupId"] = t.SqsParameters.MessageGroupId }).ToList();
        Ensure(
            parameters.Count == 1 && parameters[0] is { } p && p.Count == 1 && (string?)p["MessageGroupId"] == Tenant,
            $"ListTargetsByRule returned SqsParameters {Repr(parameters)}");

        string[] markers = [FidelityContext.UniqueName("fair-a-"), FidelityContext.UniqueName("fair-b-")];
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. markers.Select(m => new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "FairProbe", Detail = Dumps(new JsonObject { ["marker"] = m }) })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents failed: {EntriesRepr(sent)}");
        var ids = markers.Zip(sent.Entries).ToDictionary(p => p.First, p => p.Second.EventId);

        var found = await Collect(ctx, url, [.. markers]);
        foreach (var m in markers)
        {
            var (eventId, group) = found[m];
            Ensure(eventId == ids[m], $"marker {Repr(m)} arrived in event {Repr(eventId)}, sent as {Repr(ids[m])}");
            Ensure(group == Tenant, $"the message for {Repr(m)} carried MessageGroupId {Repr(group)}, expected {Repr(Tenant)}");
        }
    }

    /// <summary>Receive until every marker in <paramref name="want"/> arrived; map marker -> (event id, MessageGroupId).</summary>
    private static async Task<Dictionary<string, (string? EventId, string? Group)>> Collect(FidelityContext ctx, string url, HashSet<string> want, double budgetS = 120.0)
    {
        var sqs = ctx.Sqs;
        var clock = FidelityTime.StartNew();
        var found = new Dictionary<string, (string?, string?)>();
        while (clock.Elapsed.TotalSeconds < budgetS && !want.IsSubsetOf(found.Keys))
        {
            var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
                MessageSystemAttributeNames = ["MessageGroupId"],
            });
            foreach (var msg in got.Messages ?? [])
            {
                var body = JsonNode.Parse(msg.Body)!;
                var mark = body["detail"]?["marker"]?.GetValue<string>() ?? "None";
                found[mark] = (body["id"]?.GetValue<string>(), msg.Attributes?.GetValueOrDefault("MessageGroupId"));
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        var missing = want.Except(found.Keys).ToList();
        Ensure(missing.Count == 0, $"markers {Repr(Sorted(missing))} never reached the queue in {Repr(budgetS)}s; got {Repr(found.ToDictionary(kv => kv.Key, kv => (kv.Value.Item1, kv.Value.Item2)))}");
        return found;
    }
}
