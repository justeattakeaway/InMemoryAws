// Translated from behavioral/events/check_anything_but_prefix_suffix_and_wildcard_lists_withhold_values_any_listed_operand_covers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFilteredBesideCatchAll;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-prefix-suffix-and-wildcard-lists-withhold-values-any-listed-operand-covers</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButPrefixSuffixAndWildcardListsWithholdValuesAnyListedOperandCovers
{
    private const string Check = "anything-but-prefix-suffix-and-wildcard-lists-withhold-values-any-listed-operand-covers";

    // Each field carries the list form of one nested anything-but operator; the fields are ANDed.
    private const string Filters = """
        {"state": [{"anything-but": {"prefix": ["init", "stop"]}}], "file": [{"anything-but": {"suffix": [".txt", ".rtf"]}}], "path": [{"anything-but": {"wildcard": ["*/lib/*", "*/bin/*"]}}]}
        """;

    // The legal neighbour escapes every listed operand of every field.
    private const string Base = """{"state": "running", "file": "report.pdf", "path": "/usr/share/doc"}""";

    // label -> (fields replaced in the base detail, does the pattern match)
    private static readonly (string Label, string Change, bool Want)[] Cases =
    [
        ("escapes-every-operand", "{}", true),
        ("state-has-first-prefix", """{"state": "initializing"}""", false),
        ("state-has-second-prefix", """{"state": "stopped"}""", false),
        ("state-prefix-only-inside", """{"state": "reinit"}""", true),
        ("file-has-first-suffix", """{"file": "notes.txt"}""", false),
        ("file-has-second-suffix", """{"file": "letter.rtf"}""", false),
        ("file-suffix-only-inside", """{"file": "notes.txt.gz"}""", true),
        ("path-has-first-glob", """{"path": "/opt/lib/x"}""", false),
        ("path-has-second-glob", """{"path": "/usr/bin/tool"}""", false),
    ];

    /// <summary>
    /// anything-but with a list of prefixes, suffixes or wildcards withholds a value any one listed
    /// operand covers, in TestEventPattern and on a live rule, and passes a value that escapes all.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-prefix-suffix-and-wildcard-lists-withhold-values-any-listed-operand-covers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var cases = Cases.Select(c => new Case(c.Label, Merge(Base, c.Change), c.Want, $"{c.Label} ({Repr(JsonNode.Parse(c.Change))})")).ToList();
        await EventsFilteredBesideCatchAll.Run(ctx, new Spec(
            Check, "ablist", "sim2real-anything-but-lists", "0f6c1d2e-3a4b-4c5d-8e9f-a0b1c2d3e4f5", Filters, cases,
            Base, "matching base event", FirstArrivalLatency: true, "filtered"));
    }

    /// <summary><c>{**base, **change}</c>.</summary>
    private static string Merge(string @base, string change)
    {
        var merged = Parse(@base);
        foreach (var (key, value) in Parse(change))
        {
            merged[key] = value?.DeepClone();
        }

        return Dumps(merged);
    }
}
