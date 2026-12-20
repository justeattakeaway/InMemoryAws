// Translated from behavioral/events/check_empty_string_pattern_delivers_only_empty_strings_and_arrays_holding_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsValueBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.empty-string-pattern-delivers-only-empty-strings-and-arrays-holding-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class EmptyStringPatternDeliversOnlyEmptyStringsAndArraysHoldingOne
{
    private const string Check = "empty-string-pattern-delivers-only-empty-strings-and-arrays-holding-one";

    // detail.v of each published event, and whether a rule matching detail.v [""] must deliver it.
    private static readonly Case[] Cases =
    [
        new("empty", "\"\"", true),
        new("space", "\" \"", false),
        new("zero", "0", false),
        new("null", "null", false),
        new("false", "false", false),
        new("empty-array", "[]", false),
        new("array-holding-empty", """["x", ""]""", true),
        new("array-without-empty", """["x", "y"]""", false),
        new("quoted-quotes", "\"\\\"\\\"\"", false),
        new("absent", null, false),
    ];

    /// <summary>
    /// A rule matching [""] delivers an event whose field is the empty string or an array holding
    /// one, and no whitespace, quoted, number, null, false, empty-array or absent value.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-null-values.html
    /// </summary>
    [Test]
    [DisplayName("events.empty-string-pattern-delivers-only-empty-strings-and-arrays-holding-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsValueBesideCatchAll.Run(ctx, new Spec(
            Check, "ebes", "sim2real.empty-string.", """{"v": [""]}""", Cases, "\"\"", """[""]"""));
    }
}
