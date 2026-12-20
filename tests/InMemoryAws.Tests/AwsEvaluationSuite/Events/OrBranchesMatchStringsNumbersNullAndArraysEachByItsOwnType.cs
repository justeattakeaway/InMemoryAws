// Translated from behavioral/events/check_or_branches_match_strings_numbers_null_and_arrays_each_by_its_own_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsMarkedCasesBesideTwin;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.or-branches-match-strings-numbers-null-and-arrays-each-by-its-own-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrBranchesMatchStringsNumbersNullAndArraysEachByItsOwnType
{
    private const string Check = "or-branches-match-strings-numbers-null-and-arrays-each-by-its-own-type";
    private const string Operand = """{"$or": [{"tier": ["gold"]}, {"level": [5]}, {"owner": [null]}]}""";

    // (label, detail fields beside the marker, whether the pattern matches)
    private static readonly Case[] Cases =
    [
        new("string-branch", """{"tier": "gold"}""", true),
        new("string-branch-in-array", """{"tier": ["silver", "gold"]}""", true),
        new("number-branch", """{"level": 5}""", true),
        new("number-branch-as-decimal", """{"level": 5.0}""", true),
        new("number-branch-in-array", """{"level": [1, 5]}""", true),
        new("null-branch", """{"owner": null}""", true),
        new("null-branch-in-array", """{"owner": [null]}""", true),
        new("second-branch-only", """{"tier": "silver", "level": 5}""", true),
        new("string-branch-other-case", """{"tier": "GOLD"}""", false),
        new("number-branch-as-string", """{"level": "5"}""", false),
        new("null-branch-as-string", """{"owner": "null"}""", false),
        new("null-branch-absent", """{"region": "west"}""", false),
        new("no-branch", """{"tier": "silver", "level": 6}""", false),
    ];

    /// <summary>
    /// A `$or` delivers an event any one branch matches, each branch comparing a string, number
    /// or null by type and across array elements, and withholds one no branch matches.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.or-branches-match-strings-numbers-null-and-arrays-each-by-its-own-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsMarkedCasesBesideTwin.Run(ctx, new Spec(Check, "orty", "sim2real-account-graded", Operand, """{"$or": [{"tier": ["gold"]}, {"level": [5]}, {"owner": [null]}]}""", Cases));
    }
}
