// Translated from behavioral/events/check_suffix_rule_matches_only_string_values_and_array_elements_ending_in_the_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsLabelledRoutes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.suffix-rule-matches-only-string-values-and-array-elements-ending-in-the-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixRuleMatchesOnlyStringValuesAndArrayElementsEndingInTheOperand
{
    private const string Check = "suffix-rule-matches-only-string-values-and-array-elements-ending-in-the-operand";

    private static readonly Case[] Cases =
    [
        new("string-ending-in-operand", """{"code": "2005"}""", true),
        new("string-equal-to-operand", """{"code": "05"}""", true),
        new("number-whose-digits-end-in-operand", """{"code": 2005}""", false),
        new("null-value", """{"code": null}""", false),
        new("array-with-one-element-ending", """{"code": ["1999", "2005"]}""", true),
        new("array-with-no-element-ending", """{"code": ["1999", "2006"]}""", false),
        new("string-not-ending-in-operand", """{"code": "2050"}""", false),
    ];

    /// <summary>
    /// `suffix` matches a string ending in its operand and an array with one such element, never a
    /// number ending in those digits or null, and a live rule delivers exactly the same events.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.suffix-rule-matches-only-string-values-and-array-elements-ending-in-the-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsLabelledRoutes.Run(ctx, new Spec(
            Check,
            "suffix",
            source => new JsonObject
            {
                ["source"] = new JsonArray(source),
                ["detail"] = new JsonObject { ["code"] = new JsonArray(new JsonObject { ["suffix"] = "05" }) },
            },
            Cases,
            MarkedDetail,
            DescribeDetail,
            "pattern",
            (filtered, expected) =>
                $"the suffix rule delivered {Repr(filtered)}; the string and array values ending in " +
                $"the operand are {Repr(expected)}"));
    }
}
