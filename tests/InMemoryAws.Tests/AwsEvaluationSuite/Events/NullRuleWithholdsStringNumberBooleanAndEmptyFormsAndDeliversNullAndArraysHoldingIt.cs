// Translated from behavioral/events/check_null_rule_withholds_string_number_boolean_and_empty_forms_and_delivers_null_and_arrays_holding_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsTaggedRuleBesideTwin;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.null-rule-withholds-string-number-boolean-and-empty-forms-and-delivers-null-and-arrays-holding-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class NullRuleWithholdsStringNumberBooleanAndEmptyFormsAndDeliversNullAndArraysHoldingIt
{
    private const string AbsentRepr = "<object object>";

    // (case, value of detail.owner, does {"owner": [null]} match)
    private static readonly Case[] Cases =
    [
        new("json-null", """{"owner": null}""", "None", true),
        new("array-holding-null", """{"owner": ["ops", null]}""", "['ops', None]", true),
        new("the-word-null", """{"owner": "null"}""", "'null'", false),
        new("empty-string", """{"owner": ""}""", "''", false),
        new("number-zero", """{"owner": 0}""", "0", false),
        new("boolean-false", """{"owner": false}""", "False", false),
        new("empty-array", """{"owner": []}""", "[]", false),
        new("empty-object", """{"owner": {}}""", "{}", false),
        new("field-absent", "{}", AbsentRepr, false),
    ];

    /// <summary>
    /// A `[null]` pattern matches JSON null and an array holding null, never the string "null",
    /// an empty string, zero, false, an empty array or object, or an absent field; a live rule agrees.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-null-values.html
    /// </summary>
    [Test]
    [DisplayName("events.null-rule-withholds-string-number-boolean-and-empty-forms-and-delivers-null-and-arrays-holding-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var outcome = await EventsTaggedRuleBesideTwin.Run(ctx, new Spec(
            "null-rule-withholds-string-number-boolean-and-empty-forms-and-delivers-null-and-arrays-holding-it",
            "nulltype",
            """{"owner": [null]}""",
            Cases,
            "ticket-assigned",
            "1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d",
            "2022-08-17T04:05:06Z",
            "null",
            "ticket-sink",
            "source-only rule",
            "null rule"));
        var leaked = Sorted(outcome.Of("null").Except(outcome.Matching));
        Ensure(leaked.Count == 0, $"the null rule delivered {Repr(leaked)}, whose owner is not null");
        Ensure(
            outcome.Is("null", outcome.Matching),
            $"the null rule delivered {Repr(Sorted(outcome.Of("null")))}, expected {Repr(Sorted(outcome.Matching))}");
        Ensure(
            outcome.Is("all", outcome.Every),
            $"the source-only rule delivered {Repr(Sorted(outcome.Of("all")))}, expected {Repr(Sorted(outcome.Every))}");
    }
}
