// Translated from behavioral/events/check_put_targets_propagate_tags_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-targets-propagate-tags-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsPropagateTagsOutsideEnumRejected
{
    private const string Check = "put-targets-propagate-tags-outside-enum-rejected";

    /// <summary>
    /// PutTargets refuses an EcsParameters.PropagateTags outside its one enum value at request
    /// validation, while TASK_DEFINITION passes it and meets the target-type check instead.
    /// </summary>
    [Test]
    [DisplayName("events.put-targets-propagate-tags-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;

        var (_, queueArn) = await CreateQueue(ctx, "sim2real-ptg-q-", Check);
        var (bus, _) = await CreateBus(ctx, "sim2real-ptg-bus-", Check);

        // A disabled rule matches nothing, so no target stored here is ever invoked.
        var rule = FidelityContext.UniqueName("sim2real-ptg-rule-");
        await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.propagate-tags") }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var taskDef = $"arn:aws:ecs:{ctx.Region}:{ctx.Account}:task-definition/{rule}:1";
        Target EcsTarget(string targetId, string propagate) => new()
        {
            Id = targetId,
            Arn = queueArn,
            EcsParameters = new EcsParameters { TaskDefinitionArn = taskDef, PropagateTags = propagate },
        };

        var got = await Refusal(() => ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [EcsTarget("pt-bad", "SERVICE")] }));
        var want = (
            "ValidationException",
            "1 validation error detected: Value 'SERVICE' at " +
            "'targets.1.member.ecsParameters.propagateTags' failed to satisfy constraint: " +
            "Member must satisfy enum value set: [TASK_DEFINITION]");
        Ensure(got == want, $"PropagateTags 'SERVICE' answered {Repr(got)}, expected {Repr(want)}");

        got = await Refusal(() => ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [EcsTarget("pt-enum", "TASK_DEFINITION")] }));
        want = ("ValidationException", "Parameter(s) EcsParameters not supported for target: pt-enum.");
        Ensure(got == want, $"PropagateTags 'TASK_DEFINITION' answered {Repr(got)}, expected {Repr(want)}");
        Ensure((await TargetIds(ctx, rule, bus)).Count == 0, "a refused target was stored on the rule");

        var @out = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "pt-plain", Arn = queueArn }] });
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["pt-plain"] }), NotFound));
        Ensure((@out.FailedEntryCount ?? 0) == 0, $"the plain target was refused: {FailedTargets(@out)}");
        var stored = await TargetIds(ctx, rule, bus);
        Ensure(stored.SequenceEqual(["pt-plain"]), $"the rule holds targets {Repr(stored)}, expected only 'pt-plain'");
    }
}
