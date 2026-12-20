// Translated from behavioral/events/check_suffix_compares_code_points_without_unicode_normalisation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFilteredBesideCatchAll;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.suffix-compares-code-points-without-unicode-normalisation</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixComparesCodePointsWithoutUnicodeNormalisation
{
    private const string Check = "suffix-compares-code-points-without-unicode-normalisation";

    private const string Precomposed = "\u00e9"; // LATIN SMALL LETTER E WITH ACUTE, one code point
    private const string Decomposed = "e\u0301"; // LATIN SMALL LETTER E + COMBINING ACUTE ACCENT, the canonical equivalent

    // label -> (value of detail.name, does a suffix of the precomposed letter match)
    private static readonly (string Label, string Value, bool Want)[] Cases =
    [
        ("ends-precomposed", "caf" + Precomposed, true),
        ("is-the-suffix", Precomposed, true),
        ("ends-decomposed", "caf" + Decomposed, false),
        ("ends-upper-case", "CAF\u00c9", false),
        ("ends-plain-e", "cafe", false),
        ("precomposed-inside", "caf" + Precomposed + "s", false),
    ];

    /// <summary>
    /// A suffix compares code points as sent: a value ending in the decomposed form of the suffix's
    /// letter is withheld by TestEventPattern and a live rule, while the precomposed form matches.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.suffix-compares-code-points-without-unicode-normalisation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var cases = Cases.Select(c => new Case(
            c.Label, Name(c.Value), c.Want, $"{c.Label} ({ReprStr(c.Value)}, code points {CodePoints(c.Value)})")).ToList();
        await EventsFilteredBesideCatchAll.Run(ctx, new Spec(
            Check, "sufuni", "sim2real-suffix-unicode", "9d8c7b6a-5f4e-4d3c-b2a1-0f9e8d7c6b5a",
            Dumps(new JsonObject { ["name"] = new JsonArray(new JsonObject { ["suffix"] = Precomposed }) }), cases,
            Name("caf" + Precomposed), "matching event", FirstArrivalLatency: false, "suffix", UnchangedField: "name"));
    }

    private static string Name(string value) => Dumps(new JsonObject { ["name"] = value });
}
