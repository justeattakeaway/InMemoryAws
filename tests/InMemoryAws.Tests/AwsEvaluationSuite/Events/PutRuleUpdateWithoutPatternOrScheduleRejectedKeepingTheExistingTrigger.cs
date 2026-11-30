// Translated from behavioral/events/check_put_rule_update_without_pattern_or_schedule_rejected_keeping_the_existing_trigger.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EcsTriggerRules;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-rule-update-without-pattern-or-schedule-rejected-keeping-the-existing-trigger</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleUpdateWithoutPatternOrScheduleRejectedKeepingTheExistingTrigger
{
    private const string Check = "put-rule-update-without-pattern-or-schedule-rejected-keeping-the-existing-trigger";
    private const string Monthly = "cron(05 23 27 * ? *)";

    /// <summary>
    /// PutRule replaces a rule whole, so re-putting an existing scheduled rule with only a new Description
    /// is refused for naming no trigger, and the rule keeps its schedule and description; the same update
    /// carrying the schedule succeeds, so an edit cannot leave a rule that never fires.
    /// </summary>
    [Test]
    [DisplayName("events.put-rule-update-without-pattern-or-schedule-rejected-keeping-the-existing-trigger")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var name = FidelityContext.UniqueName("sim2real-ebecs-");
        var arn = await Rule(ctx, name, Tags(Check), r =>
        {
            r.ScheduleExpression = Monthly;
            r.Description = "with trigger";
        });
        Ensure((await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = name })).ScheduleExpression == Monthly, "the scheduled rule must exist first");

        var got = await Error(() => ev.PutRuleAsync(new PutRuleRequest { Name = name, Description = "retitled" }));
        var expected = ("ValidationException", "Parameter(s) EventPattern or ScheduleExpression must be specified.");
        Ensure(got == expected, $"an update naming no trigger must be {Repr(expected)}, got {Repr(got)}");
        var kept = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = name });
        Ensure(
            (kept.Arn, kept.ScheduleExpression, kept.Description, kept.State?.Value) == (arn, Monthly, "with trigger", "ENABLED"),
            "the refused update must leave the rule untouched, DescribeRule reads " +
            Repr((kept.ScheduleExpression, kept.Description, kept.State?.Value)));
        Ensure(kept.EventPattern is null, $"the refused update must not add a pattern, got {Repr(kept.EventPattern)}");

        // Restore: the same update carrying the schedule is accepted.
        var again = await ev.PutRuleAsync(new PutRuleRequest { Name = name, ScheduleExpression = Monthly, Description = "retitled" });
        Ensure(again.RuleArn == arn, $"the valid update must keep the rule's ARN {arn}, got {Repr(again.RuleArn)}");
        var after = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = name });
        Ensure(
            (after.ScheduleExpression, after.Description) == (Monthly, "retitled"),
            $"the valid update must apply, DescribeRule reads {Repr((after.ScheduleExpression, after.Description))}");
    }
}
