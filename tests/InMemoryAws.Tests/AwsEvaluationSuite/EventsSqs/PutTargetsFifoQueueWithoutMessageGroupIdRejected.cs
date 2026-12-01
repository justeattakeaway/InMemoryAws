// Translated from behavioral/events__sqs/check_put_targets_fifo_queue_without_message_group_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-targets-fifo-queue-without-message-group-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsFifoQueueWithoutMessageGroupIdRejected
{
    private const string Check = "put-targets-fifo-queue-without-message-group-id-rejected";
    private const string Source = "sim2real.fifo.nogroup";
    private const string GroupId = "sim2real-orders";

    /// <summary>
    /// PutTargets refuses a FIFO queue target that names no SqsParameters message group and
    /// registers nothing; the same target with a MessageGroupId is accepted and delivers in it.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-targets-fifo-queue-without-message-group-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var (bus, rule, url, queueArn) = await EventsFifoGroupTarget.Create(ctx, Check, "fng", Source);

        // Registered before the refused call: a target accepted by mistake is still removed.
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["fifo-queue"] }), NotFound));

        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "fifo-queue", Arn = queueArn }] }),
            resp => $"PutTargets accepted a FIFO queue target with no message group: {FailedTargets(resp)}");
        Ensure(
            got == ("ValidationException", "Parameter(s) SqsParameters must be specified for target: fifo-queue."),
            $"PutTargets without SqsParameters was refused with {Repr(got)}");

        var registered = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        Ensure(registered.Count == 0, $"the refused target was registered anyway: {Repr(registered.Select(t => t.Id).ToList())}");

        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "fifo-queue", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = GroupId } }],
        });
        Ensure(put.FailedEntryCount == 0, $"PutTargets with a MessageGroupId failed: {FailedTargets(put)}");

        var marker = FidelityContext.UniqueName("fng-");
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "FifoProbe", Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents failed: {EntriesRepr(sent)}");

        var arrived = await EventsFifoGroupTarget.Arrived(ctx, url);
        Ensure(
            arrived.SequenceEqual([(marker, GroupId)]),
            $"the FIFO queue received {Repr(arrived)}, expected one message {Repr(marker)} in group {Repr(GroupId)}");
    }
}
