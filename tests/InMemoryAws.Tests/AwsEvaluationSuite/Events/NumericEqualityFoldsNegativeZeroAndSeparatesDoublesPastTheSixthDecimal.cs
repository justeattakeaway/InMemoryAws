// Translated from behavioral/events/check_numeric_equality_folds_negative_zero_and_separates_doubles_past_the_sixth_decimal.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsEveryEventControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.numeric-equality-folds-negative-zero-and-separates-doubles-past-the-sixth-decimal</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericEqualityFoldsNegativeZeroAndSeparatesDoublesPastTheSixthDecimal
{
    private const string Check = "numeric-equality-folds-negative-zero-and-separates-doubles-past-the-sixth-decimal";

    // Either operand admits the event: values in one field's list are alternatives.
    private const string Matchers = """[{"numeric": ["=", 0]}, {"numeric": ["=", 0.1]}]""";

    // label -> (JSON text of detail.level, whether either equality holds for it)
    private static readonly Case[] Spellings =
    [
        Spelling("zero", "0", true),
        Spelling("negative-zero", "-0", true),
        Spelling("negative-zero-fraction", "-0.0", true),
        Spelling("zero-with-exponent", "0e5", true),
        Spelling("ten-to-minus-seven", "1e-7", false),
        Spelling("ten-to-minus-three-hundred", "1e-300", false),
        Spelling("smallest-subnormal", "4.9e-324", false),
        Spelling("negative-tiny", "-1e-300", false),
        Spelling("one-tenth", "0.1", true),
        Spelling("one-tenth-seventeen-digits", "0.10000000000000001", true),
        Spelling("one-tenth-as-exponent", "1e-1", true),
        Spelling("seventh-decimal-apart", "0.1000001", false),
        Spelling("tenth-decimal-apart", "0.1000000001", false),
        Spelling("next-double-below-one-tenth", "0.09999999999999999", false),
    ];

    /// <summary>
    /// `numeric` "=" compares binary64 doubles: -0 equals 0 and 0.10000000000000001 equals 0.1,
    /// while 1e-7, a subnormal and values apart only past the sixth decimal stay distinct.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.numeric-equality-folds-negative-zero-and-separates-doubles-past-the-sixth-decimal")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsEveryEventControl.Run(ctx, new Spec(
            Check, "numeq", "sim2real-gauge-sample", "c3d4e5f6-0718-4293-a4b5-c6d7e8f90a1b", "2025-11-20T05:10:00Z",
            $$"""{"level": {{Matchers}}}""", Repr(JsonNode.Parse(Matchers)), Spellings));
    }

    /// <summary><c>_detail_text</c>: detail JSON keeping the level exactly as spelled; a serializer would respell it.</summary>
    private static Case Spelling(string label, string level, bool equal)
    {
        var detail = $$"""{"level": {{level}}, "label": "{{label}}"}""";
        return new(label, detail, detail, equal);
    }
}
