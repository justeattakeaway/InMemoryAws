// Translated from behavioral/events/check_monthly_cron_rule_round_trips_and_omits_event_pattern.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EcsTriggerRules;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.monthly-cron-rule-round-trips-and-omits-event-pattern</summary>
[Category("AwsEvaluationSuite")]
public sealed class MonthlyCronRuleRoundTripsAndOmitsEventPattern
{
    private static List<Tag> ResourceTags() =>
    [
        new Tag { Key = "sim2real:managed", Value = "true" },
        new Tag { Key = "sim2real", Value = "eventbridge-ecs-trigger" },
    ];

    /// <summary>
    /// A monthly cron rule round-trips byte-for-byte through DescribeRule and ListRules (leading
    /// zero kept, State ENABLED, default bus) and never-set EventPattern, RoleArn and ManagedBy stay
    /// absent.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-scheduled-rule-pattern.html
    /// </summary>
    [Test]
    [DisplayName("events.monthly-cron-rule-round-trips-and-omits-event-pattern")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var tok = FidelityContext.UniqueName("sim2real-ebecs-");
        const string expr = "cron(05 23 27 * ? *)";
        var arn = await Rule(ctx, tok, ResourceTags(), r =>
        {
            r.ScheduleExpression = expr;
            r.Description = "monthly scheduled ECS task";
        });
        var d = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = tok });
        var got = new Dictionary<string, object?>
        {
            ["Name"] = d.Name,
            ["Arn"] = d.Arn,
            ["ScheduleExpression"] = d.ScheduleExpression,
            ["State"] = d.State?.Value,
            ["Description"] = d.Description,
            ["EventBusName"] = d.EventBusName,
        };
        var want = new Dictionary<string, object?>
        {
            ["Name"] = tok,
            ["Arn"] = arn,
            ["ScheduleExpression"] = expr,
            ["State"] = "ENABLED",
            ["Description"] = "monthly scheduled ECS task",
            ["EventBusName"] = "default",
        };
        Ensure(want.All(kv => Equals(got[kv.Key], kv.Value)), $"DescribeRule must round-trip the schedule rule, got {Repr(got)}");
        var filled = new List<string>();
        if (d.EventPattern is not null)
        {
            filled.Add("EventPattern");
        }

        if (d.ManagedBy is not null)
        {
            filled.Add("ManagedBy");
        }

        if (d.RoleArn is not null)
        {
            filled.Add("RoleArn");
        }

        Ensure(filled.Count == 0, $"members never set must stay absent, DescribeRule carries {Repr(filled)}");

        var listed = (await ev.ListRulesAsync(new ListRulesRequest { NamePrefix = tok })).Rules ?? [];
        Ensure(listed.Select(r => r.Name).SequenceEqual([tok]), $"ListRules by prefix must find exactly the rule, got {Repr(listed.Select(r => r.Name).ToList())}");
        var r = listed[0];
        Ensure(
            (r.ScheduleExpression, r.State?.Value, r.Arn) == (expr, "ENABLED", arn),
            $"ListRules must agree with DescribeRule, got {Repr((r.ScheduleExpression, r.State?.Value, r.Arn))}");
        Ensure(r.EventPattern is null, $"ListRules must not invent an EventPattern, got {Repr(r.EventPattern)}");
    }
}
