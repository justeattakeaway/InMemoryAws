// Translated from behavioral/events/check_anything_but_prefix_withholds_prefixed_values_fully_prefixed_arrays_empty_arrays_and_absence.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsMarkedCasesBesideTwin;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-prefix-withholds-prefixed-values-fully-prefixed-arrays-empty-arrays-and-absence</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButPrefixWithholdsPrefixedValuesFullyPrefixedArraysEmptyArraysAndAbsence
{
    private const string Check = "anything-but-prefix-withholds-prefixed-values-fully-prefixed-arrays-empty-arrays-and-absence";
    private const string Operand = """{"anything-but": {"prefix": "init"}}""";

    // (label, detail fields beside the marker, whether the pattern matches)
    private static readonly Case[] Cases =
    [
        new("other-string", """{"state": "running"}""", true),
        new("prefix-in-upper-case", """{"state": "INITIAL"}""", true),
        new("empty-string", """{"state": ""}""", true),
        new("number", """{"state": 5}""", true),
        new("null", """{"state": null}""", true),
        new("boolean", """{"state": true}""", true),
        new("array-with-escaping-element", """{"state": ["initial", "running"]}""", true),
        new("equals-prefix", """{"state": "init"}""", false),
        new("starts-with-prefix", """{"state": "initial"}""", false),
        new("array-all-prefixed", """{"state": ["initial", "init"]}""", false),
        new("empty-array", """{"state": []}""", false),
        new("absent", """{"phase": "running"}""", false),
    ];

    /// <summary>
    /// `anything-but` `prefix` withholds a string starting with the prefix, an array of only such
    /// strings, an empty array and an absent field; numbers, null and other strings deliver.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-prefix-withholds-prefixed-values-fully-prefixed-arrays-empty-arrays-and-absence")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsMarkedCasesBesideTwin.Run(ctx, new Spec(Check, "abpfx", "sim2real-job-changed", Operand, """{"state": [{"anything-but": {"prefix": "init"}}]}""", Cases));
    }
}
