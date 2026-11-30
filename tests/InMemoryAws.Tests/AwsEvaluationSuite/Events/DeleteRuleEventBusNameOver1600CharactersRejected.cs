// Translated from behavioral/events/check_delete_rule_event_bus_name_over_1600_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.delete-rule-event-bus-name-over-1600-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRuleEventBusNameOver1600CharactersRejected
{
    private const string Check = "delete-rule-event-bus-name-over-1600-characters-rejected";
    private const int MaxBusName = 1600;

    /// <summary>
    /// DeleteRule refuses an EventBusName longer than 1600 characters and keeps the rule; the
    /// bus's ARN form, inside the bound, then deletes it.
    /// </summary>
    [Test]
    [DisplayName("events.delete-rule-event-bus-name-over-1600-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-drl-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var rule = FidelityContext.UniqueName("sim2real-drl-rule-");
        await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.delete-rule-length") }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var over = new string('b', MaxBusName + 1);
        var got = await Refusal(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = over }));
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{over}' at 'eventBusName' failed to satisfy " +
            $"constraint: Member must have length less than or equal to {MaxBusName}");
        Ensure(got == want, $"a {over.Length}-character EventBusName answered {Repr(got)}, expected {Repr(want)}");

        var kept = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(kept.Name == rule, $"the rule read back as {Repr(kept.Name)} after the refusal");

        // The legal neighbour: the bus's ARN form, well inside the bound, deletes the rule.
        var busArn = (await ev.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bus })).Arn;
        await ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = busArn });
        var gone = await Refusal(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }));
        var wantGone = ("ResourceNotFoundException", $"Rule {rule} does not exist on EventBus {bus}.");
        Ensure(gone == wantGone, $"DescribeRule after the delete answered {Repr(gone)}, expected {Repr(wantGone)}");
    }
}
