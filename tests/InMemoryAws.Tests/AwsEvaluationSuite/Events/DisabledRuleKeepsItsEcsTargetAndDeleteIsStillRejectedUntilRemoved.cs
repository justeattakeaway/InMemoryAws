// Translated from behavioral/events/check_disabled_rule_keeps_its_ecs_target_and_delete_is_still_rejected_until_removed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EcsTriggerRules;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.disabled-rule-keeps-its-ecs-target-and-delete-is-still-rejected-until-removed</summary>
[Category("AwsEvaluationSuite")]
public sealed class DisabledRuleKeepsItsEcsTargetAndDeleteIsStillRejectedUntilRemoved
{
    private const string Check = "disabled-rule-keeps-its-ecs-target-and-delete-is-still-rejected-until-removed";

    /// <summary>
    /// Disabling a scheduled rule keeps its ECS target attached, so DeleteRule on the DISABLED rule is still
    /// refused for having targets and the rule and target survive; only after RemoveTargets does the delete
    /// succeed. Switching a trigger off is not a way around the ordered teardown.
    /// </summary>
    [Test]
    [DisplayName("events.disabled-rule-keeps-its-ecs-target-and-delete-is-still-rejected-until-removed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var tok = FidelityContext.UniqueName("sim2real-ebecs-");
        // The Python creates this role in IAM only so the target can name it; the cloud never assumes it.
        var role = ctx.RoleArn($"{tok}-ev");
        await Rule(ctx, tok, Tags(Check), r => r.ScheduleExpression = "cron(05 23 27 * ? *)");
        var ecs = new EcsParameters
        {
            TaskDefinitionArn = $"arn:aws:ecs:{ctx.Region}:{ctx.Account}:task-definition/{tok}:1",
            TaskCount = 1,
            LaunchType = LaunchType.EC2,
        };
        var put = await ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = tok,
            Targets =
            [
                new Target { Id = "Target0", RoleArn = role, EcsParameters = ecs, Arn = $"arn:aws:ecs:{ctx.Region}:{ctx.Account}:cluster/{tok}" },
            ],
        });
        Ensure((put.FailedEntryCount ?? 0) == 0, $"PutTargets rejected the ECS target: {FailedTargets(put)}");

        await ev.DisableRuleAsync(new DisableRuleRequest { Name = tok });
        Ensure((await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = tok })).State == RuleState.DISABLED, "DisableRule must leave the rule DISABLED");
        var targets = (await ev.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = tok })).Targets ?? [];
        var listed = targets.Select(t => (t.Id, t.EcsParameters?.TaskDefinitionArn)).ToList();
        Ensure(
            listed.SequenceEqual([("Target0", ecs.TaskDefinitionArn)]),
            $"disabling the rule must keep its ECS target, got {Repr(listed)}");

        var got = await Error(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = tok }));
        var expected = ("ValidationException", "Rule can't be deleted since it has targets.");
        Ensure(got == expected, $"DeleteRule on the DISABLED rule with a target must be {Repr(expected)}, got {Repr(got)}");
        Ensure((await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = tok })).State == RuleState.DISABLED, "the refused delete must leave the rule DISABLED");
        var ids = ((await ev.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = tok })).Targets ?? []).Select(t => t.Id).ToList();
        Ensure(ids.SequenceEqual(["Target0"]), $"the refused delete must leave the target, got {Repr(ids)}");

        var removed = await ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = tok, Ids = ["Target0"] });
        Ensure((removed.FailedEntryCount ?? 0) == 0, $"RemoveTargets failed: {Repr((removed.FailedEntries ?? []).Select(e => e.TargetId).ToList())}");
        await ev.DeleteRuleAsync(new DeleteRuleRequest { Name = tok });
        got = await Error(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = tok }));
        expected = ("ResourceNotFoundException", $"Rule {tok} does not exist on EventBus default.");
        Ensure(got == expected, $"after the ordered delete DescribeRule must be {Repr(expected)}, got {Repr(got)}");
    }
}
