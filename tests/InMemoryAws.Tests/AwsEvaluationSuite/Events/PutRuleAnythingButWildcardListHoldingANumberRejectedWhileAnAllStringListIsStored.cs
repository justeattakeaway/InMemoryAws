// Translated from behavioral/events/check_put_rule_anything_but_wildcard_list_holding_a_number_rejected_while_an_all_string_list_is_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-rule-anything-but-wildcard-list-holding-a-number-rejected-while-an-all-string-list-is-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleAnythingButWildcardListHoldingANumberRejectedWhileAnAllStringListIsStored
{
    private const string Check = "put-rule-anything-but-wildcard-list-holding-a-number-rejected-while-an-all-string-list-is-stored";
    private const string Reason = "Unsupported anything-but pattern: wildcard";

    /// <summary>
    /// PutRule refuses an `anything-but` `wildcard` list holding a number beside a glob and stores
    /// no rule, while the list with that number written as a string glob is stored unchanged.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.put-rule-anything-but-wildcard-list-holding-a-number-rejected-while-an-all-string-list-is-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var (bus, _) = await NewBus(ctx, "sim2real-abwn-bus-", Check);

        var goodPattern = Pattern("*/tmp/*", "7*");
        var (good, _) = await NewRule(ctx, bus, "sim2real-abwn-str-", goodPattern, Check, state: RuleState.ENABLED);
        var stored = await ReadRule(ctx, good, bus);
        Ensure(
            JsonNode.DeepEquals(Parse(stored.EventPattern), Parse(goodPattern)),
            $"the all-string rule reads back as {Repr(stored.EventPattern)}, not {Repr(goodPattern)}");

        var bad = FidelityContext.UniqueName("sim2real-abwn-num-");
        var badPattern = Pattern("*/tmp/*", 7);

        // Registered before the call so a rule wrongly accepted is still removed.
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = bad, EventBusName = bus }), NotFound));
        var got = await Refused(() => events.PutRuleAsync(new PutRuleRequest
        {
            Name = bad, EventBusName = bus, EventPattern = badPattern, State = RuleState.ENABLED, Tags = Tags(Check),
        }));

        // The parser reports the column just past the bracket that opens the glob list.
        var column = badPattern.IndexOf("[\"*/tmp/*\"", StringComparison.Ordinal) + 2;
        var expected = PatternRefusal(badPattern, Reason, column);
        Ensure(got == expected, $"PutRule with a number in the glob list answered {Repr(got)}, not {Repr(expected)}");

        var missing = await Refused(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = bad, EventBusName = bus }));
        (string?, string?) wantMissing = ("ResourceNotFoundException", $"Rule {bad} does not exist on EventBus {bus}.");
        Ensure(missing == wantMissing, $"after the refusal DescribeRule answered {Repr(missing)}, not {Repr(wantMissing)}");
    }

    private static Task<(string? Code, string? Message)> Refused<T>(Func<Task<T>> call)
        where T : class =>
        Refusal(call, answer => $"the call was expected to be refused but returned {answer}");

    private static string Pattern(params JsonNode[] globs) => Dumps(new JsonObject
    {
        ["source"] = new JsonArray("example.storage"),
        ["detail"] = new JsonObject
        {
            ["path"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonObject { ["wildcard"] = new JsonArray(globs) } }),
        },
    });
}
