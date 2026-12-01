// Translated from behavioral/events/check_delete_rule_name_outside_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.delete-rule-name-outside-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRuleNameOutsidePatternRejected
{
    private const string Check = "delete-rule-name-outside-pattern-rejected";
    private const string NamePattern = @"[\.\-_A-Za-z0-9]+";

    /// <summary>
    /// DeleteRule refuses a name with a character outside letters, digits, '.', '-' and '_' and
    /// keeps the rule; the same name with only permitted characters then deletes it.
    /// </summary>
    [Test]
    [DisplayName("events.delete-rule-name-outside-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-drn-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        // The legal name uses every punctuation mark the pattern permits.
        var rule = FidelityContext.UniqueName("sim2real-drn.rule_");
        await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.delete-rule-name") }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var bad = $"{rule}#1";
        var got = await Refusal(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = bad, EventBusName = bus }));
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{bad}' at 'name' failed to satisfy constraint: " +
            $"Member must satisfy regular expression pattern: {NamePattern}");
        Ensure(got == want, $"DeleteRule with a '#' in the name answered {Repr(got)}, expected {Repr(want)}");

        var kept = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(
            (kept.Name, kept.State?.Value) == (rule, "DISABLED"),
            $"after the refused delete the rule reads {Repr(kept.Name)} / {Repr(kept.State?.Value)}, " +
            "expected it unchanged and DISABLED");

        await ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus });
        var gone = await Refusal(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }));
        var wantGone = ("ResourceNotFoundException", $"Rule {rule} does not exist on EventBus {bus}.");
        Ensure(gone == wantGone, $"DescribeRule after the delete answered {Repr(gone)}, expected {Repr(wantGone)}");
    }
}
