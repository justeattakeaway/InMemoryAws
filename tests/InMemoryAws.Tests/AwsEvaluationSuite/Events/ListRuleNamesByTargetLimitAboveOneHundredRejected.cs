// Translated from behavioral/events/check_list_rule_names_by_target_limit_above_one_hundred_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.list-rule-names-by-target-limit-above-one-hundred-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRuleNamesByTargetLimitAboveOneHundredRejected
{
    private const string Check = "list-rule-names-by-target-limit-above-one-hundred-rejected";
    private const string TargetId = "idle-queue-target";

    /// <summary>
    /// ListRuleNamesByTarget accepts a Limit of 100 and refuses 101 with a validation error, and
    /// the refusal leaves the queue's rule listed for it unchanged.
    /// </summary>
    [Test]
    [DisplayName("events.list-rule-names-by-target-limit-above-one-hundred-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-rnlimit-bus-");
        var rule = FidelityContext.UniqueName("sim2real-rnlimit-rule-");

        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = """{"source": ["sim2real.never-sent"]}""",
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-rnlimit-q-", Check);
        await AllowEventBridge(ctx, queueUrl, queueArn, ruleArn);

        var put = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = TargetId, Arn = queueArn }] });
        Ensure((put.FailedEntryCount ?? 0) == 0, $"PutTargets failed entries: {Repr(put.FailedEntryCount)}");
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [TargetId] }), NotFound));

        var atLimit = await ev.ListRuleNamesByTargetAsync(new ListRuleNamesByTargetRequest { TargetArn = queueArn, EventBusName = bus, Limit = 100 });
        var atLimitNames = atLimit.RuleNames ?? [];
        Ensure(atLimitNames.SequenceEqual([rule]), $"Limit=100 listed {atLimitNames.Count} rule name(s), expected only the check's rule");

        var overMaximum = 101; // a variable: the SDK's analyzer refuses the literal
        var got = await Refusal(() => ev.ListRuleNamesByTargetAsync(new ListRuleNamesByTargetRequest { TargetArn = queueArn, EventBusName = bus, Limit = overMaximum }));
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value '101' at 'limit' failed to satisfy constraint: " +
                "Member must have value less than or equal to 100"),
            $"Limit=101 gave {Repr(got)}");

        var after = (await ev.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        Ensure(
            after.Select(t => (t.Id, t.Arn)).SequenceEqual([(TargetId, queueArn)]),
            $"after the refusal the rule lists {after.Count} target(s), expected the one queue target");
        var names = (await ev.ListRuleNamesByTargetAsync(new ListRuleNamesByTargetRequest { TargetArn = queueArn, EventBusName = bus })).RuleNames ?? [];
        Ensure(names.SequenceEqual([rule]), $"after the refusal {names.Count} rule name(s) listed, expected one");
    }
}
