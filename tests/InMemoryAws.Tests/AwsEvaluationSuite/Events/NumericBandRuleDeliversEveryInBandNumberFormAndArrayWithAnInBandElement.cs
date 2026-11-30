// Translated from behavioral/events/check_numeric_band_rule_delivers_every_in_band_number_form_and_array_with_an_in_band_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsLabelledRoutes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.numeric-band-rule-delivers-every-in-band-number-form-and-array-with-an-in-band-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericBandRuleDeliversEveryInBandNumberFormAndArrayWithAnInBandElement
{
    private const string Check = "numeric-band-rule-delivers-every-in-band-number-form-and-array-with-an-in-band-element";

    // (label, the reading's JSON text, does the band match); the Detail column holds the reading.
    private static readonly Case[] Cases =
    [
        new("lower-bound-integer", "10", true),
        new("fraction-inside-the-band", "19.75", true),
        new("exponent-notation-inside-the-band", "1.5e1", true),
        new("negative-exponent-inside-the-band", "125E-1", true),
        new("array-with-one-in-band-element", "[3, 15]", true),
        new("upper-bound-excluded", "20", false),
        new("numeric-string", "\"15\"", false),
        new("array-with-no-in-band-element", "[3, 25]", false),
    ];

    /// <summary>The detail object as JSON text, keeping the reading's literal number form.</summary>
    private static string Detail(string reading, string marker) =>
        "{\"marker\": " + Dumps(JsonValue.Create(marker)) + ", \"reading\": " + reading + "}";

    /// <summary>
    /// A `numeric` band matches its inclusive lower bound, a fraction, exponent forms and an array
    /// holding an in-band element, never its open upper bound or a numeric string; a live rule agrees.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.numeric-band-rule-delivers-every-in-band-number-form-and-array-with-an-in-band-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsLabelledRoutes.Run(ctx, new Spec(
            Check,
            "numeric",
            source => new JsonObject
            {
                ["source"] = new JsonArray(source),
                ["detail"] = new JsonObject { ["reading"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray(">=", 10, "<", 20) }) },
            },
            [.. Cases.Select(c => c with { Detail = Detail(c.Detail, "probe") })],
            (c, marker) => Detail(Cases.Single(x => x.Label == c.Label).Detail, marker),
            c => $"(reading {Cases.Single(x => x.Label == c.Label).Detail})",
            "numeric",
            (filtered, expected) =>
                $"the numeric rule delivered {Repr(filtered)}; the in-band readings are " +
                $"{Repr(expected)}"));
    }
}
