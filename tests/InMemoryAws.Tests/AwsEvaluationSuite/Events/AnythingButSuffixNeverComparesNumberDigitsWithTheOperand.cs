// Translated from behavioral/events/check_anything_but_suffix_never_compares_number_digits_with_the_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsEveryEventControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-suffix-never-compares-number-digits-with-the-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButSuffixNeverComparesNumberDigitsWithTheOperand
{
    private const string Check = "anything-but-suffix-never-compares-number-digits-with-the-operand";
    private const string Matcher = """{"anything-but": {"suffix": "5"}}""";

    // label -> (detail.code as sent, whether the matcher admits the event)
    private static readonly Case[] Values =
    [
        Value("number-with-trailing-digit", "25", true),
        Value("number-equal-to-operand", "5", true),
        Value("fraction-with-trailing-digit", "2.5", true),
        Value("null", "null", true),
        Value("boolean", "true", true),
        Value("string-with-suffix", "\"25\"", false),
        Value("string-equal-to-operand", "\"5\"", false),
        Value("string-with-leading-operand", "\"52\"", true),
        Value("array-of-one-number", "[25]", true),
        Value("array-of-suffixed-string-and-number", "[\"25\", 7]", true),
        Value("array-of-suffixed-strings", "[\"25\", \"35\"]", false),
    ];

    /// <summary>
    /// `anything-but` `suffix` "5" admits numbers such as 25 or 2.5, since only strings are
    /// compared, and withholds the strings "25" and "5" and an array of only such strings.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-suffix-never-compares-number-digits-with-the-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsEveryEventControl.Run(ctx, new Spec(
            Check, "absn", "sim2real-reading-sample", "9b2c4d6e-8f01-4a23-b456-c789d0e1f2a3", "2025-09-02T16:45:00Z",
            $$"""{"code": [{{Matcher}}]}""", Repr(JsonNode.Parse(Matcher)), Values));
    }

    private static Case Value(string label, string code, bool admitted) =>
        new(label, $$"""{"code": {{code}}}""", $$"""{"code": {{code}}, "label": "{{label}}"}""", admitted);
}
