// Translated from behavioral/events__sqs/check_put_targets_message_group_id_over_one_hundred_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-targets-message-group-id-over-one-hundred-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsMessageGroupIdOverOneHundredCharactersRejected
{
    private const string Check = "put-targets-message-group-id-over-one-hundred-characters-rejected";
    private const string Source = "sim2real.fifo.grouplen";

    /// <summary>
    /// SqsParameters.MessageGroupId is capped at 100 characters: 101 is refused and registers no
    /// target, while exactly 100 is accepted and becomes the delivered message's group verbatim.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-targets-message-group-id-over-one-hundred-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var atLimit = new string('g', 100);
        var overLimit = atLimit + "x";
        var (bus, rule, url, queueArn) = await EventsFifoGroupTarget.Create(ctx, Check, "glen", Source);

        // Registered before the refused call: a target accepted by mistake is still removed.
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["grouped"] }), NotFound));

        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "grouped", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = overLimit } }],
            }),
            resp => $"PutTargets accepted a FIFO queue target with no message group: {FailedTargets(resp)}");
        Ensure(
            got == ("ValidationException",
                $"1 validation error detected: Value '{overLimit}' at " +
                "'targets.1.member.sqsParameters.messageGroupId' failed to satisfy constraint: " +
                "Member must have length less than or equal to 100"),
            $"PutTargets with a 101-character MessageGroupId was refused with {Repr(got)}");

        var registered = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        Ensure(registered.Count == 0, $"the refused target was registered anyway: {Repr(registered.Select(t => t.Id).ToList())}");

        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "grouped", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = atLimit } }],
        });
        Ensure(put.FailedEntryCount == 0, $"a 100-character MessageGroupId failed: {FailedTargets(put)}");

        var marker = FidelityContext.UniqueName("glen-");
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "GroupLength", Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents failed: {EntriesRepr(sent)}");

        var arrived = await EventsFifoGroupTarget.Arrived(ctx, url);
        Ensure(
            arrived.SequenceEqual([(marker, atLimit)]),
            $"received (marker, group) {Repr(arrived)}, expected one message {Repr(marker)} in the 100-character group");
    }
}
