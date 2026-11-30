// Translated from behavioral/events/check_anything_but_list_rule_withholds_excluded_values_all_excluded_arrays_and_absent_fields.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsLabelledRoutes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-list-rule-withholds-excluded-values-all-excluded-arrays-and-absent-fields</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButListRuleWithholdsExcludedValuesAllExcludedArraysAndAbsentFields
{
    private const string Check = "anything-but-list-rule-withholds-excluded-values-all-excluded-arrays-and-absent-fields";

    // (label, detail object, does `anything-but ["stopped", "overloaded"]` match)
    private static readonly Case[] Cases =
    [
        new("excluded-value", """{"state": "stopped"}""", false),
        new("other-excluded-value", """{"state": "overloaded"}""", false),
        new("array-of-only-excluded-values", """{"state": ["overloaded", "stopped"]}""", false),
        new("field-absent", """{"phase": "running"}""", false),
        new("excluded-value-in-other-case", """{"state": "STOPPED"}""", true),
        new("value-not-excluded", """{"state": "running"}""", true),
    ];

    /// <summary>
    /// An `anything-but` string list withholds each excluded value, an array holding only excluded
    /// values and an event without the field, while a case variant and another value are delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-list-rule-withholds-excluded-values-all-excluded-arrays-and-absent-fields")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsLabelledRoutes.Run(ctx, new Spec(
            Check,
            "abut",
            source => new JsonObject
            {
                ["source"] = new JsonArray(source),
                ["detail"] = new JsonObject { ["state"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonArray("stopped", "overloaded") }) },
            },
            Cases,
            MarkedDetail,
            DescribeDetail,
            "pattern",
            (filtered, expected) =>
                $"the anything-but rule delivered {Repr(filtered)}; only the case variant and the " +
                $"unlisted value {Repr(expected)} escape the exclusion list"));
    }
}
