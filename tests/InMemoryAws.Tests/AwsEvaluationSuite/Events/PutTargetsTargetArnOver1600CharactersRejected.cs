// Translated from behavioral/events/check_put_targets_target_arn_over_1600_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-targets-target-arn-over-1600-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsTargetArnOver1600CharactersRejected
{
    private const string Check = "put-targets-target-arn-over-1600-characters-rejected";
    private const int ArnMax = 1600;

    /// <summary>
    /// PutTargets refuses a target ARN longer than 1600 characters and attaches nothing,
    /// while the same rule accepts a well-formed queue ARN.
    /// </summary>
    [Test]
    [DisplayName("events.put-targets-target-arn-over-1600-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-arnlen-bus-");
        var rule = FidelityContext.UniqueName("sim2real-arnlen-rule-");

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.arnlen") }),
            State = RuleState.ENABLED,
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var (_, queueArn) = await CreateQueue(ctx, "sim2real-arnlen-q-", Check);

        var longArn = queueArn + new string('x', ArnMax + 1 - queueArn.Length);
        Ensure(longArn.Length == ArnMax + 1, $"built an ARN of {longArn.Length} characters");
        var got = await Refusal(() => events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "too-long", Arn = longArn }],
        }));
        var expected = (
            "ValidationException",
            $"1 validation error detected: Value '{longArn}' at 'targets.1.member.arn' failed to " +
            $"satisfy constraint: Member must have length less than or equal to {ArnMax}");
        Ensure(got == expected, $"a {ArnMax + 1}-character target ARN gave {Repr(got)}, expected {Repr(expected)}");
        Ensure((await TargetIds(ctx, rule, bus)).Count == 0, "the refused PutTargets left a target on the rule");

        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["queue"] }), NotFound));
        var ok = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "queue", Arn = queueArn }] });
        Ensure((ok.FailedEntryCount ?? 0) == 0, $"the queue ARN was not accepted: {FailedTargets(ok)}");
        var ids = await TargetIds(ctx, rule, bus);
        Ensure(ids.SequenceEqual(["queue"]), $"ListTargetsByRule returned {Repr(ids)}, expected only 'queue'");
    }
}
