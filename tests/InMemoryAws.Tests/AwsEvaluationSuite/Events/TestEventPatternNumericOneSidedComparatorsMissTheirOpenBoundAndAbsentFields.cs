// Translated from behavioral/events/check_test_event_pattern_numeric_one_sided_comparators_miss_their_open_bound_and_absent_fields.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-numeric-one-sided-comparators-miss-their-open-bound-and-absent-fields</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternNumericOneSidedComparatorsMissTheirOpenBoundAndAbsentFields
{
    /// <summary>
    /// One-sided `numeric` comparators miss their own open bound and every number on its far
    /// side, an absent or empty-array field, and an `$or` of two comparisons when neither holds.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-numeric-one-sided-comparators-miss-their-open-bound-and-absent-fields")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        Task<bool> Judge(string pattern, string detail) => JudgeEvent(events, ctx.Region, pattern, detail);

        // Each number as Python's repr (and json.dumps) writes it: 1e6 is 1000000.0.
        var comparators = new (string Op, string Bound, string[] Hits, string[] Misses)[]
        {
            (">", "10", ["10.000001", "11", "1000000.0"], ["10", "9.999999", "-1000000000.0"]),
            ("<", "-4", ["-4.5", "-100"], ["-4", "-3.999", "0"]),
            (">=", "0.25", ["0.25", "7"], ["0.2499", "-0.25"]),
            ("<=", "2000.0", ["2000", "-1"], ["2000.001", "3000.0"]),
        };
        foreach (var (op, bound, hits, misses) in comparators)
        {
            var pattern = $$$"""{"detail": {"load": [{"numeric": ["{{{op}}}", {{{bound}}}]}]}}""";
            var gotHits = new Dictionary<string, object?>();
            foreach (var v in hits)
            {
                gotHits[v] = await Judge(pattern, $$"""{"load": {{v}}}""");
            }

            Ensure(gotHits.Values.All(r => r is true), $"numeric [{ReprStr(op)}, {bound}] must match {Repr(gotHits)}");
            var gotMisses = new Dictionary<string, object?>();
            foreach (var v in misses)
            {
                gotMisses[v] = await Judge(pattern, $$"""{"load": {{v}}}""");
            }

            var missed = Sorted(gotMisses.Where(kv => kv.Value is true).Select(kv => kv.Key));
            Ensure(missed.Count == 0, $"numeric [{ReprStr(op)}, {bound}] matched {Repr(missed)} of {Repr(gotMisses)}");
        }

        var above = """{"detail": {"load": [{"numeric": [">", 10]}]}}""";
        var shapes = new Dictionary<string, string>
        {
            ["field-absent"] = """{"other": 50}""",
            ["empty-array"] = """{"load": []}""",
            ["nested"] = """{"load": {"v": 50}}""",
        };
        var gotShapes = new Dictionary<string, object?>();
        foreach (var (k, d) in shapes)
        {
            gotShapes[k] = await Judge(above, d);
        }

        var matched = Sorted(gotShapes.Where(kv => kv.Value is true).Select(kv => kv.Key));
        Ensure(matched.Count == 0, $"numeric ['>', 10] matched non-number shapes {Repr(matched)} of {Repr(gotShapes)}");

        var either = """{"detail": {"$or": [{"cpu": [{"numeric": [">", 90]}]}, {"mem": [{"numeric": [">=", 75]}]}]}}""";
        var gotOr = new Dictionary<string, object?>
        {
            ["neither"] = await Judge(either, """{"cpu": 90, "mem": 74.9}"""),
            ["cpu-only"] = await Judge(either, """{"cpu": 90.5, "mem": 10}"""),
            ["mem-only"] = await Judge(either, """{"cpu": 5, "mem": 75}"""),
        };
        var wantOr = new Dictionary<string, object?> { ["neither"] = false, ["cpu-only"] = true, ["mem-only"] = true };
        Ensure(gotOr.All(kv => Equals(kv.Value, wantOr[kv.Key])), $"$or of numeric comparisons gave {Repr(gotOr)}, want {Repr(wantOr)}");
    }

    /// <summary>Result of TestEventPattern for an event carrying <paramref name="detail"/>.</summary>
    private static async Task<bool> JudgeEvent(AmazonEventBridgeClient events, string region, string pattern, string detail)
    {
        var @event = new JsonObject
        {
            ["id"] = "5a6b7c8d-9e0f-4a1b-8c2d-3e4f5a6b7c8d",
            ["source"] = "example.telemetry",
            ["detail-type"] = "Host Sample",
            ["account"] = "111122223333",
            ["region"] = region,
            ["time"] = "2025-05-06T07:08:09Z",
            ["resources"] = new JsonArray(),
            ["detail"] = JsonNode.Parse(detail),
        };
        var @out = await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(Parse(pattern)), Event = Dumps(@event) });
        Ensure(@out.Result is not null, $"Result is not a boolean: {Repr(@out.Result)}");
        return @out.Result.Value;
    }
}
