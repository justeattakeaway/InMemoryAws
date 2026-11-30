// Translated from behavioral/events/check_equals_ignore_case_rule_folds_case_of_strings_and_array_elements_but_not_numbers_or_null.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsLabelledRoutes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.equals-ignore-case-rule-folds-case-of-strings-and-array-elements-but-not-numbers-or-null</summary>
[Category("AwsEvaluationSuite")]
public sealed class EqualsIgnoreCaseRuleFoldsCaseOfStringsAndArrayElementsButNotNumbersOrNull
{
    private const string Check = "equals-ignore-case-rule-folds-case-of-strings-and-array-elements-but-not-numbers-or-null";

    // (label, detail object, does the equals-ignore-case pattern match)
    private static readonly Case[] Cases =
    [
        new("upper-case-string", """{"tier": "GOLD"}""", true),
        new("mixed-case-string", """{"tier": "gOlD"}""", true),
        new("longer-string-sharing-the-prefix", """{"tier": "Golden"}""", false),
        new("null-value", """{"tier": null}""", false),
        new("array-with-one-case-variant", """{"tier": ["silver", "GoLd"]}""", true),
        new("array-without-a-variant", """{"tier": ["silver", "bronze"]}""", false),
        new("number-equal-to-a-digit-operand", """{"level": 7}""", false),
        new("string-equal-to-a-digit-operand", """{"level": "7"}""", true),
    ];

    /// <summary>
    /// `equals-ignore-case` folds the case of a string and of each array element, never matches a
    /// longer string, null, or a number equal to a digit operand, and a live rule agrees.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.equals-ignore-case-rule-folds-case-of-strings-and-array-elements-but-not-numbers-or-null")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsLabelledRoutes.Run(ctx, new Spec(
            Check,
            "eqic",
            source => new JsonObject
            {
                ["source"] = new JsonArray(source),
                ["detail"] = new JsonObject
                {
                    ["$or"] = new JsonArray(
                        new JsonObject { ["tier"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = "gold" }) },
                        new JsonObject { ["level"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = "7" }) }),
                },
            },
            Cases,
            MarkedDetail,
            DescribeDetail,
            "pattern",
            (filtered, expected) =>
                $"the equals-ignore-case rule delivered {Repr(filtered)}; the case-folded string and " +
                $"array matches are {Repr(expected)}"));
    }
}
