// Translated from behavioral/events/check_put_rule_anything_but_suffix_or_wildcard_number_operand_rejected_and_no_rule_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-rule-anything-but-suffix-or-wildcard-number-operand-rejected-and-no-rule-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleAnythingButSuffixOrWildcardNumberOperandRejectedAndNoRuleStored
{
    private const string Check = "put-rule-anything-but-suffix-or-wildcard-number-operand-rejected-and-no-rule-stored";

    /// <summary>
    /// PutRule refuses an `anything-but` `suffix` or `wildcard` whose operand is a number, stores
    /// no rule under that name, and accepts the same rule with the operand as a string.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.put-rule-anything-but-suffix-or-wildcard-number-operand-rejected-and-no-rule-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-abnum-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var cases = new (string Matcher, int Bad, string Good, string Reason)[]
        {
            ("suffix", 5, "5", "prefix/suffix match pattern must be a string"),
            ("wildcard", 5, "5*", "Unsupported anything-but pattern: wildcard"),
        };
        foreach (var (matcher, bad, good, reason) in cases)
        {
            var name = FidelityContext.UniqueName($"sim2real-abnum-{matcher}-");
            ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
            var refused = Dumps(new JsonObject { ["detail"] = new JsonObject { ["file"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonObject { [matcher] = bad } }) } });
            var (code, message) = await Refusal(
                () => events.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, EventPattern = refused, State = RuleState.ENABLED, Tags = Tags(Check) }),
                answer => $"the call was expected to be refused but returned {answer}");
            Ensure(code == "InvalidEventPatternException", $"anything-but {matcher} with operand {bad}: code {Repr(code)}, expected InvalidEventPatternException");

            // The first line states the reason; the parser position in the pattern text follows it.
            var head = (message ?? "").Split('\n')[0];
            Ensure(head == $"Event pattern is not valid. Reason: {reason}", $"anything-but {matcher} with operand {bad}: message {Repr(message)} does not state {Repr(reason)}");

            var (absent, missing) = await Refusal(
                () => events.DescribeRuleAsync(new DescribeRuleRequest { Name = name, EventBusName = bus }),
                answer => $"the call was expected to be refused but returned {answer}");
            Ensure(absent == "ResourceNotFoundException", $"after the refusal DescribeRule gave {Repr(absent)}, expected ResourceNotFoundException");
            var missingHead = (missing ?? "").Split(" on EventBus ")[0];
            Ensure(missingHead == $"Rule {name} does not exist", $"after the refusal DescribeRule said {Repr(missing)}, expected it to name the missing rule");

            var accepted = Dumps(new JsonObject { ["detail"] = new JsonObject { ["file"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonObject { [matcher] = good } }) } });
            var arn = (await events.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, EventPattern = accepted, State = RuleState.ENABLED, Tags = Tags(Check) })).RuleArn;
            var wantArn = $"arn:aws:events:{ctx.Region}:{ctx.Account}:rule/{bus}/{name}";
            Ensure(arn == wantArn, $"the string-operand rule's ARN is {Repr(arn)}, expected {Repr(wantArn)}");
            var stored = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = name, EventBusName = bus });
            Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored.EventPattern), JsonNode.Parse(accepted)), $"the stored pattern is {Repr(stored.EventPattern)}, expected {Repr(accepted)}");
        }
    }
}
