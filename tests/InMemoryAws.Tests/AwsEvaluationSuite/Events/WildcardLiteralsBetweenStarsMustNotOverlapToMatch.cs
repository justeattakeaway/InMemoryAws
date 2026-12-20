// Translated from behavioral/events/check_wildcard_literals_between_stars_must_not_overlap_to_match.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFilteredBesideCatchAll;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.wildcard-literals-between-stars-must-not-overlap-to-match</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardLiteralsBetweenStarsMustNotOverlapToMatch
{
    private const string Check = "wildcard-literals-between-stars-must-not-overlap-to-match";

    // A glob whose one literal repeats after a star, so overlapping occurrences can mislead a matcher.
    private const string Glob = "*aba*aba";

    // label -> value of detail.tag. None holds a glob metacharacter other than the star, so a
    // case-sensitive whole-string glob (fnmatchcase) computes each verdict.
    private static readonly (string Label, string Value)[] Values =
    [
        ("two-adjacent-copies", "abaaba"),
        ("copies-share-a-letter", "ababa"),
        ("three-overlapping-copies", "abababa"),
        ("copies-with-text-between", "xabazaba"),
        ("one-copy-only", "aba"),
        ("text-after-the-last-copy", "abaabax"),
        ("other-case", "ABAABA"),
    ];

    /// <summary>
    /// A wildcard whose literal repeats after a star matches only when the copies fit without
    /// sharing characters: TestEventPattern and a live rule withhold an overlapping value.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.wildcard-literals-between-stars-must-not-overlap-to-match")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var cases = Values.Select(v => new Case(
            v.Label, Tag(v.Value), FnmatchCase(v.Value, Glob), $"{v.Label} ({ReprStr(v.Value)} against {ReprStr(Glob)})")).ToList();
        await EventsFilteredBesideCatchAll.Run(ctx, new Spec(
            Check, "wcover", "sim2real-wildcard-overlap", "5b1e7c40-2d9a-4f3b-9c6e-1a2b3c4d5e6f",
            Dumps(new JsonObject { ["tag"] = new JsonArray(new JsonObject { ["wildcard"] = Glob }) }), cases,
            Tag("abaaba"), "matching event", FirstArrivalLatency: false, "wildcard"));
    }

    private static string Tag(string value) => Dumps(new JsonObject { ["tag"] = value });

    /// <summary><c>fnmatch.fnmatchcase</c> for a glob whose only metacharacter is <c>*</c>.</summary>
    private static bool FnmatchCase(string value, string glob) =>
        Regex.IsMatch(value, "^" + string.Join(".*", glob.Split('*').Select(Regex.Escape)) + "$", RegexOptions.Singleline);
}
