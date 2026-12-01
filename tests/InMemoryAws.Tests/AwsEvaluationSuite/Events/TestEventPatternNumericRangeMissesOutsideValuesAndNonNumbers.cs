// Translated from behavioral/events/check_test_event_pattern_numeric_range_misses_outside_values_and_non_numbers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-numeric-range-misses-outside-values-and-non-numbers</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternNumericRangeMissesOutsideValuesAndNonNumbers
{
    private const double Low = -2.5;
    private const double High = 40;

    /// <summary>
    /// A `numeric` range `> -2.5, &lt;= 40` misses every number outside it, the open lower bound
    /// itself, and a numeric string, null or boolean, while numbers inside it and 40 match.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-numeric-range-misses-outside-values-and-non-numbers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var pattern = Parse("""{"detail": {"weight": [{"numeric": [">", -2.5, "<=", 40]}]}}""");

        static bool Inside(double x) => Low < x && x <= High;

        // Each number as Python's repr() spells it, which is also how json.dumps writes it.
        string[] numbers = ["-2.5", "-2.4999", "0", "39.99", "40", "40.0001", "40.0", "-3", "1000.0"];
        var want = numbers.ToDictionary(n => n, n => Inside(double.Parse(n, CultureInfo.InvariantCulture)));
        Ensure(want.Values.Any(v => v) && !want.Values.All(v => v), $"setup: {Repr(want)} needs both verdicts");
        var got = new Dictionary<string, bool>();
        foreach (var n in numbers)
        {
            got[n] = await Verdict(ctx, pattern, JsonNode.Parse(n));
        }

        Ensure(numbers.All(n => got[n] == want[n]), $"numeric [> {Repr(Low)}, <= {High}] verdicts {Repr(got)}, expected {Repr(want)}");

        // Values of another JSON type never satisfy a numeric operand, even when they spell a number.
        (string Kind, JsonNode? Value)[] nonNumbers = [("string", "10"), ("null", null), ("boolean", true), ("object", new JsonObject { ["n"] = 10 })];
        var gotTypes = new Dictionary<string, bool>();
        foreach (var (kind, value) in nonNumbers)
        {
            gotTypes[kind] = await Verdict(ctx, pattern, value);
        }

        var matched = Sorted(gotTypes.Where(kv => kv.Value).Select(kv => kv.Key));
        Ensure(matched.Count == 0, $"numeric range matched non-number values: {Repr(matched)} of {Repr(gotTypes)}");

        var gotMixed = await Verdict(ctx, pattern, new JsonArray("10", 100, null));
        Ensure(!gotMixed, $"an array with no in-range number gave {Repr(gotMixed)}");
        var gotOne = await Verdict(ctx, pattern, new JsonArray("10", 10));
        Ensure(gotOne, $"an array holding the number 10 gave {Repr(gotOne)}, expected True");
    }

    /// <summary>TestEventPattern's Result for an event whose detail carries `weight = value`.</summary>
    private static Task<bool> Verdict(FidelityContext ctx, JsonObject pattern, JsonNode? value) =>
        EventsFidelity.Verdict(ctx, pattern, new JsonObject
        {
            ["id"] = "2b3c4d5e-6f7a-4b8c-9d0e-1f2a3b4c5d6e",
            ["source"] = "example.scale",
            ["detail-type"] = "Reading",
            ["account"] = "111122223333",
            ["region"] = "us-west-2",
            ["time"] = "2024-09-10T11:12:13Z",
            ["resources"] = new JsonArray(),
            ["detail"] = new JsonObject { ["weight"] = value },
        });
}
