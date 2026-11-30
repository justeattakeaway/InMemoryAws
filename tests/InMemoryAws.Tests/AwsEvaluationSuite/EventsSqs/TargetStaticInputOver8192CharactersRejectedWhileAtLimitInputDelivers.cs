// Translated from behavioral/events__sqs/check_target_static_input_over_8192_characters_rejected_while_at_limit_input_delivers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.target-static-input-over-8192-characters-rejected-while-at-limit-input-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class TargetStaticInputOver8192CharactersRejectedWhileAtLimitInputDelivers
{
    private const string Check = "target-static-input-over-8192-characters-rejected-while-at-limit-input-delivers";
    private const string TargetId = "static-input";

    /// <summary>A JSON object of exactly <paramref name="size"/> characters carrying <paramref name="token"/>.</summary>
    private static string Document(string token, int size)
    {
        var shell = Dumps(new JsonObject { ["token"] = token, ["fill"] = "" });
        var text = Dumps(new JsonObject { ["token"] = token, ["fill"] = new string('f', size - shell.Length) });
        Ensure(text.Length == size, $"built a {text.Length}-character document, wanted {size}");
        return text;
    }

    /// <summary>
    /// A target's constant Input of exactly 8192 characters replaces the event byte for byte at
    /// the queue, while an 8193-character Input is refused and the stored Input is left unchanged.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.target-static-input-over-8192-characters-rejected-while-at-limit-input-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-static-in-bus-");
        var rule = FidelityContext.UniqueName("sim2real-static-in-rule-");
        var source = $"sim2real.{rule}";
        var token = Guid.NewGuid().ToString("N");
        var fits = Document(token, 8192);
        var tooBig = Document(token, 8193);

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-static-in-q-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(source) }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, queueUrl, queueArn, ruleArn);

        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = TargetId, Arn = queueArn, Input = fits }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [TargetId] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"the 8192-character Input failed: {FailedTargets(put)}");
        await events.EnableRuleAsync(new EnableRuleRequest { Name = rule, EventBusName = bus });

        // A new rule can miss its first events while routing goes live, so a bounded number are sent.
        string? body = null;
        var deadline = FidelityTime.StartNew();
        for (var i = 0; i < 12; i++)
        {
            var resp = await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = "static-input", Detail = Dumps(new JsonObject { ["not"] = "forwarded" }) }],
            });
            Ensure(resp.FailedEntryCount == 0, $"PutEvents reported a failed entry: {EntriesRepr(resp)}");
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, WaitTimeSeconds = 10 })).Messages ?? [];
            if (got.Count > 0)
            {
                body = got[0].Body;
                break;
            }

            if (deadline.Elapsed.TotalSeconds > 120)
            {
                break;
            }
        }

        Ensure(body is not null, "no message reached the queue from the enabled rule");
        Ensure(
            body == fits,
            $"the queue received {body.Length} characters, expected the 8192-character Input verbatim; starts {Repr(body[..Math.Min(80, body.Length)])}");

        var refused = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = TargetId, Arn = queueArn, Input = tooBig }] }),
            result => $"expected a refusal, the call returned {FailedTargets(result)}");
        Ensure(
            refused == ("ValidationException",
                $"1 validation error detected: Value '{tooBig}' at 'targets.1.member.input' " +
                "failed to satisfy constraint: Member must have length less than or equal to 8192"),
            $"an 8193-character Input gave code {Repr(refused.Code)}, message starting {Repr((refused.Message ?? "")[..Math.Min(120, (refused.Message ?? "").Length)])}");

        var listed = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        Ensure(
            listed.Select(t => (t.Id, t.Input)).SequenceEqual([(TargetId, fits)]),
            $"after the refused update the rule lists {listed.Count} target(s) with Input lengths {Repr(listed.Select(t => (t.Input ?? "").Length).ToList())}, expected one of 8192");
    }
}
