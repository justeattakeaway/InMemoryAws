// Translated from behavioral/events/check_anything_but_prefix_never_compares_number_digits_with_the_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsEveryEventControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-prefix-never-compares-number-digits-with-the-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButPrefixNeverComparesNumberDigitsWithTheOperand
{
    private const string Check = "anything-but-prefix-never-compares-number-digits-with-the-operand";
    private const string Matcher = """{"anything-but": {"prefix": "12"}}""";

    // label -> (detail.code as sent, whether the matcher admits the event)
    private static readonly Case[] Values =
    [
        Value("number-with-leading-digits", "123", true),
        Value("number-equal-to-operand", "12", true),
        Value("fraction-with-leading-digits", "120.5", true),
        Value("negative-number", "-12", true),
        Value("null", "null", true),
        Value("string-with-prefix", "\"123\"", false),
        Value("string-equal-to-operand", "\"12\"", false),
        Value("string-with-infix", "\"x123\"", true),
        Value("array-of-one-number", "[123]", true),
        Value("array-of-prefixed-string-and-number", "[\"123\", 5]", true),
        Value("array-of-prefixed-strings", "[\"123\", \"124\"]", false),
    ];

    /// <summary>
    /// `anything-but` `prefix` "12" admits numbers such as 123 or 12, since only strings are
    /// compared, and withholds the strings "123" and "12" and an array of only such strings.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-prefix-never-compares-number-digits-with-the-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsEveryEventControl.Run(ctx, new Spec(
            Check, "abpn", "sim2real-counter-sample", "6a1e0f3c-2b7d-4c8e-9f10-a2b3c4d5e6f7", "2025-07-14T08:30:00Z",
            $$"""{"code": [{{Matcher}}]}""", Repr(JsonNode.Parse(Matcher)), Values));
    }

    private static Case Value(string label, string code, bool admitted) =>
        new(label, $$"""{"code": {{code}}}""", $$"""{"code": {{code}}, "label": "{{label}}"}""", admitted);
}
