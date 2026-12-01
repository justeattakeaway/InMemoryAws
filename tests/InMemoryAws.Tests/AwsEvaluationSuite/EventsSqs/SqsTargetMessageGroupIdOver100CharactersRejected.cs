// Translated from behavioral/events__sqs/check_sqs_target_message_group_id_over_100_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.sqs-target-message-group-id-over-100-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SqsTargetMessageGroupIdOver100CharactersRejected
{
    private const string Check = "sqs-target-message-group-id-over-100-characters-rejected";
    private const int GroupMax = 100;
    private const string Source = "sim2real.fifogroup";

    /// <summary>
    /// A FIFO queue target's MessageGroupId of 101 characters is refused and attaches nothing;
    /// one of exactly 100 is accepted and is the group of the message the event delivers.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.sqs-target-message-group-id-over-100-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-fifogrp-bus-");
        var rule = FidelityContext.UniqueName("sim2real-fifogrp-rule-");
        var queue = FidelityContext.UniqueName("sim2real-fifogrp-q-") + ".fifo";
        var marker = FidelityContext.UniqueName("m-");

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            State = RuleState.ENABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queue,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        var over = new string('g', GroupMax + 1);
        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "over", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = over } }],
            }),
            result => $"the call was expected to be refused but succeeded: {FailedTargets(result)}");
        var expected = (
            "ValidationException",
            $"1 validation error detected: Value '{over}' at " +
            "'targets.1.member.sqsParameters.messageGroupId' failed to satisfy constraint: " +
            $"Member must have length less than or equal to {GroupMax}");
        Ensure(got == expected, $"a {over.Length}-character group id gave {Repr(got)}, expected {Repr(expected)}");
        Ensure((await Targets(ctx, rule, bus)).Count == 0, "the refused PutTargets left a target on the rule");

        var group = new string('g', GroupMax);
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["at-limit"] }), NotFound));
        var ok = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "at-limit", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = group } }],
        });
        Ensure(ok.FailedEntryCount == 0, $"the 100-character group id was refused: {FailedTargets(ok)}");
        var stored = (await Targets(ctx, rule, bus)).Select(t => t.SqsParameters?.MessageGroupId).ToList();
        Ensure(stored.SequenceEqual([group]), $"ListTargetsByRule stored group ids of lengths {Repr(stored.Select(s => (s ?? "").Length).ToList())}");

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "fifo group", Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents failed an entry: {EntriesRepr(sent)}");

        var msg = await FirstMessage(ctx, url);
        var delivered = Parse(msg.Body);
        Ensure(PyEqual(delivered["detail"], new JsonObject { ["marker"] = marker }), $"the queue received detail {Repr(delivered["detail"])}");
        var gotGroup = msg.Attributes["MessageGroupId"];
        Ensure(gotGroup == group, $"the message's group id has {gotGroup.Length} characters, expected {GroupMax}");
    }

    /// <summary>The first message to reach <paramref name="url"/>, with its system attributes; delivery is asynchronous.</summary>
    private static async Task<Message> FirstMessage(FidelityContext ctx, string url, double budgetS = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 10,
                MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }
        }

        throw Fail($"no event reached the FIFO queue within {budgetS:0}s");
    }
}
