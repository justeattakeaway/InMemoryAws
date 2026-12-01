// Translated from behavioral/events/check_put_targets_query_string_value_with_a_control_character_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-targets-query-string-value-with-a-control-character-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsQueryStringValueWithAControlCharacterRejected
{
    private const string Check = "put-targets-query-string-value-with-a-control-character-rejected";

    /// <summary>
    /// PutTargets refuses a query-string value holding a TAB on its pattern before any target-type rule,
    /// while the same value holding an LF, which the pattern admits, reaches the target-type refusal.
    /// </summary>
    [Test]
    [DisplayName("events.put-targets-query-string-value-with-a-control-character-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;

        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-qsp-", Check);

        var (bus, _) = await CreateBus(ctx, "sim2real-qsp-bus-", Check);
        var rule = FidelityContext.UniqueName("sim2real-qsp-rule-");
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.qsp.check") }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, queueUrl, queueArn, ruleArn);

        var plain = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "plain", Arn = queueArn }] });
        ctx.OnCleanup(Teardown(
            () => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["plain", "newline", "control"] }),
            NotFound));
        Ensure((plain.FailedEntryCount ?? 0) == 0, $"a plain queue target was not added: {FailedTargets(plain)}");

        var newline = await Refusal(() => ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [WithQuery("newline", queueArn, "line\nfeed")],
        }));
        Ensure(
            newline == ("ValidationException", "Parameter(s) HttpParameters not supported for target: newline."),
            $"a query-string value holding LF on a queue target was answered with {Repr(newline)}");

        var control = await Refusal(() => ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [WithQuery("control", queueArn, "tab\there")],
        }));
        Ensure(
            control == (
                "ValidationException",
                "1 validation error detected: Value '{mode=tab\there}' at " +
                "'targets.1.member.httpParameters.queryStringParameters' failed to satisfy constraint: " +
                "Map value must satisfy constraint: [Member must have length less than or equal to 512, " +
                "Member must have length greater than or equal to 0, Member must satisfy regular " +
                @"expression pattern: [^\x00-\x09\x0B\x0C\x0E-\x1F\x7F]+]"),
            $"a query-string value holding TAB was answered with {Repr(control)}");

        var ids = await TargetIds(ctx, rule, bus);
        Ensure(ids.SequenceEqual(["plain"]), $"after both refusals the rule's targets are {Repr(ids)}, expected ['plain']");
    }

    private static Target WithQuery(string targetId, string arn, string mode) =>
        new() { Id = targetId, Arn = arn, HttpParameters = new HttpParameters { QueryStringParameters = new() { ["mode"] = mode } } };
}
