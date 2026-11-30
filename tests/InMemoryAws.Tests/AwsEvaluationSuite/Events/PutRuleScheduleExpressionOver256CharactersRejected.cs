// Translated from behavioral/events/check_put_rule_schedule_expression_over_256_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-rule-schedule-expression-over-256-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleScheduleExpressionOver256CharactersRejected
{
    private const string Check = "put-rule-schedule-expression-over-256-characters-rejected";

    private static readonly string Minutes = string.Join(",", Enumerable.Range(0, 60));
    private static readonly string Hours = string.Join(",", Enumerable.Range(0, 24));

    // Two well-formed cron expressions that differ only in their day-of-month list, so the one
    // past the bound is refused for its length alone.
    private static readonly string AtLimit = $"cron({Minutes} {Hours} 1,2,3,4,5,10 * ? *)";
    private static readonly string OverLimit = $"cron({Minutes} {Hours} 1,2,3,4,5,6,7 * ? *)";
    private const string Short = "cron(15 3 1 * ? *)";

    private static string LengthMessage(string value) =>
        $"1 validation error detected: Value '{value}' at 'scheduleExpression' failed to " +
        "satisfy constraint: Member must have length less than or equal to 256";

    /// <summary>
    /// A schedule expression of exactly 256 characters is stored verbatim, while one of 257 is
    /// refused both on a new rule, which is then never created, and on an update, which leaves the
    /// stored schedule untouched.
    /// </summary>
    [Test]
    [DisplayName("events.put-rule-schedule-expression-over-256-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        Ensure(AtLimit.Length == 256, $"at-limit expression is {AtLimit.Length} characters");
        Ensure(OverLimit.Length == 257, $"over-limit expression is {OverLimit.Length} characters");
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var kept = FidelityContext.UniqueName("sim2real-sched-len-");
        var refused = FidelityContext.UniqueName("sim2real-sched-len-x-");

        await events.PutRuleAsync(new PutRuleRequest { Name = kept, ScheduleExpression = Short, State = RuleState.DISABLED, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = kept }), NotFound));

        await events.PutRuleAsync(new PutRuleRequest { Name = kept, ScheduleExpression = AtLimit, State = RuleState.DISABLED });
        var stored = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = kept });
        Ensure(stored.ScheduleExpression == AtLimit, $"the 256-character schedule was stored as {Repr(stored.ScheduleExpression)}");
        Ensure(stored.State == RuleState.DISABLED, $"rule state is {Repr(stored.State?.Value)}");

        var got = await Refusal(() => events.PutRuleAsync(new PutRuleRequest { Name = kept, ScheduleExpression = OverLimit, State = RuleState.DISABLED }));
        Ensure(got == ("ValidationException", LengthMessage(OverLimit)), $"updating to a 257-character schedule gave {Repr(got)}");
        var after = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = kept });
        Ensure(after.ScheduleExpression == AtLimit, $"a refused update changed the stored schedule to {Repr(after.ScheduleExpression)}");

        var (created, error) = await FidelityContext.Capture(() => events.PutRuleAsync(new PutRuleRequest
        {
            Name = refused,
            ScheduleExpression = OverLimit,
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        }));
        if (error is null)
        {
            ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = refused }), NotFound));
            throw Fail($"a 257-character schedule created a rule: {created!.RuleArn}");
        }

        got = (error.Code, error.Message);
        Ensure(got == ("ValidationException", LengthMessage(OverLimit)), $"creating a rule with a 257-character schedule gave {Repr(got)}");
        var missing = await Refusal(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = refused }));
        Ensure(
            missing == ("ResourceNotFoundException", $"Rule {refused} does not exist on EventBus default."),
            $"reading the refused rule gave {Repr(missing)}");
    }
}
