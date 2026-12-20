// Translated from behavioral/events/check_null_pattern_withholds_empty_string_null_text_and_arrays_without_null.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsValueBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.null-pattern-withholds-empty-string-null-text-and-arrays-without-null</summary>
[Category("AwsEvaluationSuite")]
public sealed class NullPatternWithholdsEmptyStringNullTextAndArraysWithoutNull
{
    private const string Check = "null-pattern-withholds-empty-string-null-text-and-arrays-without-null";

    // detail.v of each published event, and whether a rule matching detail.v [null] must deliver it.
    private static readonly Case[] Cases =
    [
        new("null", "null", true),
        new("array-holding-null", """["x", null]""", true),
        new("empty", "\"\"", false),
        new("null-text", "\"null\"", false),
        new("empty-array", "[]", false),
        new("array-of-null-text", """["null"]""", false),
        new("empty-object", "{}", false),
        new("zero", "0", false),
        new("absent", null, false),
    ];

    /// <summary>
    /// A rule matching [null] withholds the empty string, the text "null", an empty array or
    /// object, zero and an absent field, and delivers JSON null and an array holding it.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-null-values.html
    /// </summary>
    [Test]
    [DisplayName("events.null-pattern-withholds-empty-string-null-text-and-arrays-without-null")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsValueBesideCatchAll.Run(ctx, new Spec(
            Check, "ebnul", "sim2real.null-match.", """{"v": [null]}""", Cases, "null", "[null]"));
    }
}
