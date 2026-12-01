// Translated from behavioral/events/check_test_event_pattern_wildcard_misses_values_its_literals_do_not_anchor.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-wildcard-misses-values-its-literals-do-not-anchor</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternWildcardMissesValuesItsLiteralsDoNotAnchor
{
    private const string Wildcard = "reports/*/q*.csv";

    /// <summary>
    /// A `wildcard` operand is anchored at both ends and case-sensitive: a value with a wrong
    /// prefix, suffix, case or a trailing extra misses, while its legal neighbours match.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-wildcard-misses-values-its-literals-do-not-anchor")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var pattern = new JsonObject { ["detail"] = new JsonObject { ["objectKey"] = new JsonArray(new JsonObject { ["wildcard"] = Wildcard }) } };

        string[] neighbours = ["reports/2024/q1.csv", "reports/a/b/q4-final.csv", "reports//q.csv"];
        string[] misses =
        [
            "reports/2024/q1.csv.bak",
            "archive/reports/2024/q1.csv",
            "Reports/2024/q1.csv",
            "reports/2024/Q1.csv",
            "reports/2024/q1.CSV",
            "reports/2024/r1.csv",
            "reports-2024/q1.csv",
        ];
        // The expectation per value is a case-sensitive glob over the whole string; no value here
        // holds a glob metacharacter other than the star, so fnmatchcase computes the same verdict.
        var glob = new Regex("^" + Regex.Escape(Wildcard).Replace(@"\*", ".*", StringComparison.Ordinal) + @"\z", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        foreach (var value in neighbours.Concat(misses))
        {
            Ensure(glob.IsMatch(value) == neighbours.Contains(value), $"setup: {Repr(value)} classified wrongly by the glob");
        }

        var gotNeighbours = new Dictionary<string, bool>();
        foreach (var v in neighbours)
        {
            gotNeighbours[v] = await Verdict(ctx, pattern, v);
        }

        Ensure(gotNeighbours.Values.All(r => r), $"wildcard {Repr(Wildcard)} must match each legal neighbour, got {Repr(gotNeighbours)}");
        var gotMisses = new Dictionary<string, bool>();
        foreach (var v in misses)
        {
            gotMisses[v] = await Verdict(ctx, pattern, v);
        }

        var matched = Sorted(gotMisses.Where(kv => kv.Value).Select(kv => kv.Key));
        Ensure(matched.Count == 0, $"wildcard {Repr(Wildcard)} matched values it does not satisfy: {Repr(matched)}");
    }

    /// <summary>TestEventPattern's Result for an event whose detail carries `objectKey = value`.</summary>
    private static Task<bool> Verdict(FidelityContext ctx, JsonObject pattern, string value) =>
        EventsFidelity.Verdict(ctx, pattern, new JsonObject
        {
            ["id"] = "0d9e8f7a-6b5c-4d3e-2f1a-0b9c8d7e6f5a",
            ["source"] = "example.storage",
            ["detail-type"] = "Object Written",
            ["account"] = "111122223333",
            ["region"] = "us-west-2",
            ["time"] = "2024-05-06T07:08:09Z",
            ["resources"] = new JsonArray(),
            ["detail"] = new JsonObject { ["objectKey"] = value },
        });
}
