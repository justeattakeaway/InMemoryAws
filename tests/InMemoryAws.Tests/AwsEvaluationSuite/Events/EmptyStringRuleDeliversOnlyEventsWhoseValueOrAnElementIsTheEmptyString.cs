// Translated from behavioral/events/check_empty_string_rule_delivers_only_events_whose_value_or_an_element_is_the_empty_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsTaggedRuleBesideTwin;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.empty-string-rule-delivers-only-events-whose-value-or-an-element-is-the-empty-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class EmptyStringRuleDeliversOnlyEventsWhoseValueOrAnElementIsTheEmptyString
{
    private const string AbsentRepr = "<object object>";

    // (case, value of detail.note, does {"note": [""]} match)
    private static readonly Case[] Cases =
    [
        new("empty-string", """{"note": ""}""", "''", true),
        new("array-holding-empty-string", """{"note": ["kept", ""]}""", "['kept', '']", true),
        new("single-space", """{"note": " "}""", "' '", false),
        new("null-value", """{"note": null}""", "None", false),
        new("empty-array", """{"note": []}""", "[]", false),
        new("number-zero", """{"note": 0}""", "0", false),
        new("boolean-false", """{"note": false}""", "False", false),
        new("field-absent", "{}", AbsentRepr, false),
    ];

    /// <summary>
    /// A `[""]` pattern matches an empty-string value and an array holding one, never a space,
    /// null, an empty array, zero, false or an absent field; a live rule delivers the same set.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-null-values.html
    /// </summary>
    [Test]
    [DisplayName("events.empty-string-rule-delivers-only-events-whose-value-or-an-element-is-the-empty-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var outcome = await EventsTaggedRuleBesideTwin.Run(ctx, new Spec(
            "empty-string-rule-delivers-only-events-whose-value-or-an-element-is-the-empty-string",
            "emptystr",
            """{"note": [""]}""",
            Cases,
            "memo-filed",
            "7c6b5a49-3827-4165-a4b3-c2d1e0f9a8b7",
            "2024-02-29T23:59:59Z",
            "empty",
            "memo-sink",
            "source-only rule",
            "empty-string rule"));
        Ensure(
            outcome.Is("empty", outcome.Matching),
            $"the empty-string rule delivered {Repr(Sorted(outcome.Of("empty")))}; the events it matches are {Repr(Sorted(outcome.Matching))}");
        Ensure(
            outcome.Is("all", outcome.Every),
            $"the source-only rule delivered {Repr(Sorted(outcome.Of("all")))}, expected {Repr(Sorted(outcome.Every))}");
    }
}
