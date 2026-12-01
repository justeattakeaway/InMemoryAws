// Translated from behavioral/events__sqs/check_fifo_target_empty_message_group_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.fifo-target-empty-message-group-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTargetEmptyMessageGroupIdRejected
{
    private const string Check = "fifo-target-empty-message-group-id-rejected";
    private const double ArrivalWaitS = 120.0;

    /// <summary>
    /// A FIFO queue target whose SqsParameters.MessageGroupId is empty is refused and not stored,
    /// while its one-character neighbour is stored and delivers into that message group.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.fifo-target-empty-message-group-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-xsvc-grpbus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var rule = FidelityContext.UniqueName("sim2real-xsvc-grprule-");
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.ENABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.group") }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-xsvc-grp-") + ".fifo",
            Tags = new() { ["sim2real"] = Check },
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        ctx.OnCleanup(Teardown(
            async () =>
            {
                var ids = await TargetIds(ctx, rule, bus);
                if (ids.Count > 0)
                {
                    await ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ids });
                }
            },
            NotFound));

        var got = await Refusal(
            () => ev.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "empty-group", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = "" } }],
            }),
            output => $"PutTargets accepted the target: {FailedTargets(output)}");
        var want = ("ValidationException", "Parameter(s) MessageGroupId not valid for target: empty-group.");
        Ensure(got == want, $"an empty MessageGroupId was answered {Repr(got)}, expected {Repr(want)}");

        var put = await ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "one-char-group", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = "g" } }],
        });
        Ensure(put.FailedEntryCount == 0, $"a one-character MessageGroupId was refused: {FailedTargets(put)}");

        var stored = (await Targets(ctx, rule, bus)).ToDictionary(t => t.Id);
        Ensure(Sorted(stored.Keys).SequenceEqual(["one-char-group"]), $"the rule stores targets {Repr(Sorted(stored.Keys))}");
        var parameters = stored["one-char-group"].SqsParameters;
        Ensure(
            parameters?.MessageGroupId == "g",
            $"stored SqsParameters were {(parameters is null ? "None" : Repr(new Dictionary<string, object?> { ["MessageGroupId"] = parameters.MessageGroupId }))}");

        var sent = await ev.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = "sim2real.group", DetailType = "group probe", Detail = Dumps(new JsonObject { ["n"] = 1 }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused the event: {EntriesRepr(sent)}");
        var eventId = sent.Entries[0].EventId;

        List<Message> msgs = [];
        var clock = FidelityTime.StartNew();
        while (msgs.Count == 0 && clock.Elapsed.TotalSeconds < ArrivalWaitS)
        {
            msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 10,
                MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
        }

        Ensure(msgs.Count > 0, $"the event never reached the FIFO queue within {Repr(ArrivalWaitS)}s");
        var delivered = msgs.Select(m => (JsonNode.Parse(m.Body)!["id"]!.GetValue<string>(), m.Attributes?.GetValueOrDefault("MessageGroupId"))).ToList();
        Ensure(delivered[0] == (eventId, "g"), $"the queue received (id, group) {Repr(delivered)}; expected the sent event in group 'g'");
    }
}
