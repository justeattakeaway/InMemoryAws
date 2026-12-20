// Translated from behavioral/events/check_test_event_pattern_equals_ignore_case_misses_absent_object_and_misplaced_fields.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-equals-ignore-case-misses-absent-object-and-misplaced-fields</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternEqualsIgnoreCaseMissesAbsentObjectAndMisplacedFields
{
    private const string Pattern = """{"detail": {"carrier": {"mode": [{"equals-ignore-case": "Air Freight"}]}}}""";

    /// <summary>
    /// `equals-ignore-case` on a nested leaf misses when the leaf is absent, holds an object or
    /// an empty string, sits at another depth, or differs by a space or a hyphen.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-equals-ignore-case-misses-absent-object-and-misplaced-fields")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        // Legal neighbour: another casing of the operand at the patterned path matches.
        var control = await Judge(events, ctx.Region, """{"carrier": {"mode": "AIR freight"}}""");
        Ensure(control, $"'AIR freight' at detail.carrier.mode gave {Repr(control)}, want True");
        var misses = new Dictionary<string, string>
        {
            ["leaf-absent"] = """{"carrier": {"service": "air freight"}}""",
            ["parent-absent"] = """{"mode": "air freight"}""",
            ["leaf-is-object"] = """{"carrier": {"mode": {"name": "air freight"}}}""",
            ["leaf-empty-string"] = """{"carrier": {"mode": ""}}""",
            ["one-level-deeper"] = """{"carrier": {"mode-info": {"mode": "air freight"}}}""",
            ["double-space"] = """{"carrier": {"mode": "air  freight"}}""",
            ["hyphenated"] = """{"carrier": {"mode": "air-freight"}}""",
            ["missing-space"] = """{"carrier": {"mode": "airfreight"}}""",
        };
        var got = new Dictionary<string, object?>();
        foreach (var (name, detail) in misses)
        {
            got[name] = await Judge(events, ctx.Region, detail);
        }

        var matched = Sorted(got.Where(kv => kv.Value is true).Select(kv => kv.Key));
        Ensure(matched.Count == 0, $"equals-ignore-case 'Air Freight' matched {Repr(matched)}; verdicts {Repr(got)}");
    }

    /// <summary>Result of TestEventPattern for PATTERN and an event carrying <paramref name="detail"/>.</summary>
    private static async Task<bool> Judge(AmazonEventBridgeClient events, string region, string detail)
    {
        var @event = new JsonObject
        {
            ["id"] = "8e7d6c5b-4a39-4281-9f0e-d1c2b3a4f5e6",
            ["source"] = "example.shipping",
            ["detail-type"] = "Consignment Booked",
            ["account"] = "111122223333",
            ["region"] = region,
            ["time"] = "2025-03-04T05:06:07Z",
            ["resources"] = new JsonArray(),
            ["detail"] = JsonNode.Parse(detail),
        };
        var @out = await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(Parse(Pattern)), Event = Dumps(@event) });
        Ensure(@out.Result is not null, $"Result is not a boolean: {Repr(@out.Result)}");
        return @out.Result.Value;
    }
}
