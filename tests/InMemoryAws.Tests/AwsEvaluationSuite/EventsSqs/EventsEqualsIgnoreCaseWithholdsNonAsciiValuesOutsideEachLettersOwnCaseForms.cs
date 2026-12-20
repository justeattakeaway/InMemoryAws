// Translated from behavioral/events__sqs/check_events_equals_ignore_case_withholds_non_ascii_values_outside_each_letters_own_case_forms.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperatorBesideTally;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-equals-ignore-case-withholds-non-ascii-values-outside-each-letters-own-case-forms</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsEqualsIgnoreCaseWithholdsNonAsciiValuesOutsideEachLettersOwnCaseForms
{
    private const string Check = "events-equals-ignore-case-withholds-non-ascii-values-outside-each-letters-own-case-forms";
    private const string Kind = "glossary term";
    private const string Matcher = "{\"detail\": {\"term\": [{\"equals-ignore-case\": \"stra\\u00dfe\"}, {\"equals-ignore-case\": \"\\u00e9t\\u00e9\"}]}}";
    private const string Primer = "\"Stra\\u00dfe\"";

    // case -> (value of detail.term, whether the rule delivers it)
    private static readonly Case[] Cases =
    [
        new("upper-keeping-sharp-s", "\"STRA\\u00dfE\"", true),
        new("sharp-s-as-upper-ss", "\"STRASSE\"", true),
        new("mixed-with-upper-ss", "\"StraSSe\"", true),
        new("upper-accented", "\"\\u00c9T\\u00c9\"", true),
        new("sharp-s-as-lower-ss", "\"strasse\"", false),
        new("sharp-s-as-mixed-ss", "\"STRAsSE\"", false),
        new("capital-sharp-s", "\"STRA\\u1e9eE\"", false),
        new("accents-dropped", "\"ETE\"", false),
        new("decomposed-accents", "\"e\\u0301te\\u0301\"", false),
    ];

    /// <summary>
    /// equals-ignore-case lets each operand letter stand for its own lower or upper-case form, so the
    /// sharp s is matched by itself or SS, never by ss, sS or the capital sharp s, and accents dropped
    /// or decomposed are withheld; TestEventPattern gives each event the same verdict.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-equals-ignore-case-withholds-non-ascii-values-outside-each-letters-own-case-forms")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsOperatorBesideTally.Run(ctx, new Spec(Check, "eicu", "sim2real.terms-", Kind, "term", Matcher, Primer, Cases, "operator"));
    }
}
