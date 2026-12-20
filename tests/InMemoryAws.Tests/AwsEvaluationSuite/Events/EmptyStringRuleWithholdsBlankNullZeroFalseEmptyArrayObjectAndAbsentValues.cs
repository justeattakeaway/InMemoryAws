// Translated from behavioral/events/check_empty_string_rule_withholds_blank_null_zero_false_empty_array_object_and_absent_values.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsMarkedCasesBesideTwin;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.empty-string-rule-withholds-blank-null-zero-false-empty-array-object-and-absent-values</summary>
[Category("AwsEvaluationSuite")]
public sealed class EmptyStringRuleWithholdsBlankNullZeroFalseEmptyArrayObjectAndAbsentValues
{
    private const string Check = "empty-string-rule-withholds-blank-null-zero-false-empty-array-object-and-absent-values";
    private const string Operand = "\"\"";

    // (label, detail fields beside the marker, whether the pattern matches)
    private static readonly Case[] Cases =
    [
        new("empty-string", """{"nickname": ""}""", true),
        new("array-holding-empty-string", """{"nickname": ["", "x"]}""", true),
        new("blank", """{"nickname": " "}""", false),
        new("letter", """{"nickname": "x"}""", false),
        new("null", """{"nickname": null}""", false),
        new("zero", """{"nickname": 0}""", false),
        new("false", """{"nickname": false}""", false),
        new("empty-array", """{"nickname": []}""", false),
        new("array-holding-blank", """{"nickname": [" "]}""", false),
        new("object", """{"nickname": {"inner": ""}}""", false),
        new("absent", """{"other": ""}""", false),
    ];

    /// <summary>
    /// An empty-string pattern withholds a blank, null, zero, false, an empty array, an object
    /// and an absent field, while the empty string and an array holding it are delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.empty-string-rule-withholds-blank-null-zero-false-empty-array-object-and-absent-values")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsMarkedCasesBesideTwin.Run(ctx, new Spec(Check, "empty", "sim2real-profile-saved", Operand, """{"nickname": [""]}""", Cases));
    }
}
