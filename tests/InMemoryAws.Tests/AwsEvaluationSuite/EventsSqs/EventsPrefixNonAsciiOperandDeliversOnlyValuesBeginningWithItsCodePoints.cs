// Translated from behavioral/events__sqs/check_events_prefix_non_ascii_operand_delivers_only_values_beginning_with_its_code_points.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperatorBesideTally;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-prefix-non-ascii-operand-delivers-only-values-beginning-with-its-code-points</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsPrefixNonAsciiOperandDeliversOnlyValuesBeginningWithItsCodePoints
{
    private const string Check = "events-prefix-non-ascii-operand-delivers-only-values-beginning-with-its-code-points";
    private const string Kind = "glossary entry";
    private const string Matcher = "{\"detail\": {\"word\": [{\"prefix\": \"\\u00fcber\"}]}}";
    private const string Primer = "\"\\u00fcbersicht\"";

    // case -> (value of detail.word, whether the rule delivers it)
    private static readonly Case[] Cases =
    [
        new("longer", "\"\\u00fcberweisung\"", true),
        new("operand-itself", "\"\\u00fcber\"", true),
        new("capital-umlaut", "\"\\u00dcberweisung\"", false),
        new("decomposed-umlaut", "\"u\\u0308berweisung\"", false),
        new("plain-u", "\"uberweisung\"", false),
        new("operand-later", "\"gr\\u00fcn-\\u00fcber\"", false),
        new("truncated", "\"\\u00fcb\"", false),
    ];

    /// <summary>
    /// A prefix operand with a non-ASCII letter delivers only values that begin with exactly its code
    /// points: a capital, decomposed or unaccented first letter, or the operand later in the value, is
    /// withheld, and TestEventPattern gives each event the same verdict.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-prefix-non-ascii-operand-delivers-only-values-beginning-with-its-code-points")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsOperatorBesideTally.Run(ctx, new Spec(Check, "pfxu", "sim2real.glossary-", Kind, "word", Matcher, Primer, Cases, "prefix"));
    }
}
