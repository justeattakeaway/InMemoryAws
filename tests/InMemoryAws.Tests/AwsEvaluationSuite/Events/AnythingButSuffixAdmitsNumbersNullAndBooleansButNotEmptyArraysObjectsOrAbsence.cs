// Translated from behavioral/events/check_anything_but_suffix_admits_numbers_null_and_booleans_but_not_empty_arrays_objects_or_absence.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsMarkedCasesBesideTwin;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-suffix-admits-numbers-null-and-booleans-but-not-empty-arrays-objects-or-absence</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButSuffixAdmitsNumbersNullAndBooleansButNotEmptyArraysObjectsOrAbsence
{
    private const string Check = "anything-but-suffix-admits-numbers-null-and-booleans-but-not-empty-arrays-objects-or-absence";
    private const string Operand = """{"anything-but": {"suffix": ".tmp"}}""";

    // (label, detail fields beside the marker, whether the pattern matches)
    private static readonly Case[] Cases =
    [
        new("number", """{"size": 5}""", true),
        new("zero", """{"size": 0}""", true),
        new("null", """{"size": null}""", true),
        new("true", """{"size": true}""", true),
        new("false", """{"size": false}""", true),
        new("number-as-string", """{"size": "5"}""", true),
        new("array-of-number-and-null", """{"size": [5, null]}""", true),
        new("array-of-one-suffixed-string", """{"size": ["x.tmp"]}""", false),
        new("empty-array", """{"size": []}""", false),
        new("object", """{"size": {"name": "x.txt"}}""", false),
        new("absent", """{"other": "x.txt"}""", false),
    ];

    /// <summary>
    /// `anything-but` `suffix` matches a number, null or boolean value as not ending with the
    /// suffix, and never an empty array, an object or an absent field, in tests and delivery.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-suffix-admits-numbers-null-and-booleans-but-not-empty-arrays-objects-or-absence")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsMarkedCasesBesideTwin.Run(ctx, new Spec(Check, "abtyp", "sim2real-size-reported", Operand, """{"size": [{"anything-but": {"suffix": ".tmp"}}]}""", Cases));
    }
}
