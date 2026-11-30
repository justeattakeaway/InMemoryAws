// Translated from behavioral/events/check_put_rule_update_to_a_cron_with_both_day_fields_rejected_keeping_the_old_schedule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EcsTriggerRules;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-rule-update-to-a-cron-with-both-day-fields-rejected-keeping-the-old-schedule</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleUpdateToACronWithBothDayFieldsRejectedKeepingTheOldSchedule
{
    private const string Check = "put-rule-update-to-a-cron-with-both-day-fields-rejected-keeping-the-old-schedule";
    private const string Monthly = "cron(05 23 27 * ? *)";

    /// <summary>
    /// Re-putting an existing scheduled rule with a cron that sets both day-of-month and day-of-week is
    /// refused and leaves the rule's previous schedule in force; a valid replacement cron is then applied,
    /// so a bad edit to a live trigger never silently stops or changes it.
    /// </summary>
    [Test]
    [DisplayName("events.put-rule-update-to-a-cron-with-both-day-fields-rejected-keeping-the-old-schedule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var name = FidelityContext.UniqueName("sim2real-ebecs-");
        var arn = await Rule(ctx, name, Tags(Check), r =>
        {
            r.ScheduleExpression = Monthly;
            r.Description = "monthly task";
        });
        var before = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = name });
        Ensure(
            (before.ScheduleExpression, before.State?.Value) == (Monthly, "ENABLED"),
            $"the rule must start as {Repr((Monthly, "ENABLED"))}, got {Repr((before.ScheduleExpression, before.State?.Value))}");

        var got = await Error(() => ev.PutRuleAsync(new PutRuleRequest { Name = name, ScheduleExpression = "cron(05 23 27 * * *)", Description = "monthly task" }));
        var expected = ("ValidationException", "Parameter ScheduleExpression is not valid.");
        Ensure(got == expected, $"an update to a cron with both day fields must be {Repr(expected)}, got {Repr(got)}");
        var kept = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = name });
        Ensure(
            (kept.Arn, kept.ScheduleExpression, kept.State?.Value, kept.Description) == (arn, Monthly, "ENABLED", "monthly task"),
            "the refused update must leave the rule as it was, DescribeRule reads " +
            Repr((kept.ScheduleExpression, kept.State?.Value, kept.Description)));
        var listed = ((await ev.ListRulesAsync(new ListRulesRequest { NamePrefix = name })).Rules ?? [])
            .Select(r => (r.Name, r.ScheduleExpression)).ToList();
        Ensure(listed.SequenceEqual([(name, Monthly)]), $"ListRules must still show the old schedule, got {Repr(listed)}");

        // Restore: the same update with `?` in day-of-week is accepted and replaces the schedule.
        const string moved = "cron(05 23 28 * ? *)";
        var again = await ev.PutRuleAsync(new PutRuleRequest { Name = name, ScheduleExpression = moved, Description = "monthly task" });
        Ensure(again.RuleArn == arn, $"a valid update must keep the rule's ARN {arn}, got {Repr(again.RuleArn)}");
        var after = (await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = name })).ScheduleExpression;
        Ensure(after == moved, $"the valid update must apply {Repr(moved)}, DescribeRule reads {Repr(after)}");
    }
}
