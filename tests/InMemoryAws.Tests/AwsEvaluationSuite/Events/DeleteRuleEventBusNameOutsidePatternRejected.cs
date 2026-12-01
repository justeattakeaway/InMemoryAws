// Translated from behavioral/events/check_delete_rule_event_bus_name_outside_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.delete-rule-event-bus-name-outside-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRuleEventBusNameOutsidePatternRejected
{
    private const string Check = "delete-rule-event-bus-name-outside-pattern-rejected";
    private const string BusPattern = @"(arn:aws[\w-]*:events:[a-z]+-[a-z]+-[\w-]+:[0-9]{12}:event-bus\/)?[/\.\-_A-Za-z0-9]+";

    /// <summary>
    /// DeleteRule refuses an EventBusName ARN whose account is not twelve digits and keeps the
    /// rule, while the bus's well-formed ARN deletes it.
    /// </summary>
    [Test]
    [DisplayName("events.delete-rule-event-bus-name-outside-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-delpat-bus-");
        var rule = FidelityContext.UniqueName("sim2real-delpat-rule-");

        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.delpat") }),
            State = RuleState.ENABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        // The neighbour of the bus's own ARN with an eleven-digit account: the ':' after the
        // account no longer fits the optional ARN prefix, and ':' is not a legal name character.
        var malformed = $"arn:aws:events:{ctx.Region}:{ctx.Account[..11]}:event-bus/{bus}";
        var got = await Refusal(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = malformed }));
        var expected = (
            "ValidationException",
            $"1 validation error detected: Value '{malformed}' at 'eventBusName' failed to satisfy " +
            $"constraint: Member must satisfy regular expression pattern: {BusPattern}");
        Ensure(got == expected, $"an EventBusName outside the pattern gave {Repr(got)}, expected {Repr(expected)}");

        var kept = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(
            (kept.Name, kept.Arn, kept.State?.Value) == (rule, ruleArn, "ENABLED"),
            $"after the refused delete the rule reads as {Repr(kept.Name)} in state {Repr(kept.State?.Value)}");

        await events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = busArn });
        got = await Refusal(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }));
        expected = ("ResourceNotFoundException", $"Rule {rule} does not exist on EventBus {bus}.");
        Ensure(got == expected, $"reading the rule deleted by bus ARN gave {Repr(got)}, expected {Repr(expected)}");
    }
}
