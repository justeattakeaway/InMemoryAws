// Translated from behavioral/events/check_put_targets_non_ascii_header_value_on_queue_target_rejected_as_unsupported_parameter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-targets-non-ascii-header-value-on-queue-target-rejected-as-unsupported-parameter</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsNonAsciiHeaderValueOnQueueTargetRejectedAsUnsupportedParameter
{
    private const string Check = "put-targets-non-ascii-header-value-on-queue-target-rejected-as-unsupported-parameter";
    private const string KeyPattern = "^[!#$%&'*+-.^_`|~0-9a-zA-Z]+$";

    /// <summary>
    /// On a queue target a non-ASCII header value is refused as an unsupported HttpParameters
    /// target, not by the value pattern, while a malformed header key fails request validation.
    /// </summary>
    [Test]
    [DisplayName("events.put-targets-non-ascii-header-value-on-queue-target-rejected-as-unsupported-parameter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;

        var (_, queueArn) = await CreateQueue(ctx, "sim2real-thv-q-", Check);
        var (bus, _) = await CreateBus(ctx, "sim2real-thv-bus-", Check);

        // A disabled rule matches nothing, so no target stored here is ever invoked.
        var rule = FidelityContext.UniqueName("sim2real-thv-rule-");
        await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.header-value") }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var got = await Refusal(() => ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [WithHeaders("hv-value", queueArn, new() { ["X-Sample"] = "café" })],
        }));
        var want = ("ValidationException", "Parameter(s) HttpParameters not supported for target: hv-value.");
        Ensure(got == want, $"a non-ASCII header value answered {Repr(got)}, expected {Repr(want)}");

        got = await Refusal(() => ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [WithHeaders("hv-key", queueArn, new() { ["X Sample"] = "cafe" })],
        }));
        want = (
            "ValidationException",
            "1 validation error detected: Value '{X Sample=cafe}' at " +
            "'targets.1.member.httpParameters.headerParameters' failed to satisfy constraint: " +
            "Map keys must satisfy constraint: [Member must have length less than or equal to 512, " +
            "Member must have length greater than or equal to 0, " +
            $"Member must satisfy regular expression pattern: {KeyPattern}]");
        Ensure(got == want, $"a header key with a space answered {Repr(got)}, expected {Repr(want)}");
        Ensure((await TargetIds(ctx, rule, bus)).Count == 0, "a refused target was stored on the rule");

        var @out = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "hv-plain", Arn = queueArn }] });
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["hv-plain"] }), NotFound));
        Ensure((@out.FailedEntryCount ?? 0) == 0, $"the plain target was refused: {FailedTargets(@out)}");
        var stored = await TargetIds(ctx, rule, bus);
        Ensure(stored.SequenceEqual(["hv-plain"]), $"the rule holds targets {Repr(stored)}, expected only 'hv-plain'");
    }

    private static Target WithHeaders(string targetId, string arn, Dictionary<string, string> headers) =>
        new() { Id = targetId, Arn = arn, HttpParameters = new HttpParameters { HeaderParameters = headers } };
}
