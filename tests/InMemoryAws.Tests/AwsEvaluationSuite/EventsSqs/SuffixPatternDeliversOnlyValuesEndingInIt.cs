// Translated from behavioral/events__sqs/check_suffix_pattern_delivers_only_values_ending_in_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsProbeBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.suffix-pattern-delivers-only-values-ending-in-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixPatternDeliversOnlyValuesEndingInIt
{
    private const string Check = "suffix-pattern-delivers-only-values-ending-in-it";
    private const string Source = "sim2real.media";
    private const string Kind = "UploadFinished";
    private const string Pattern = """{"source": ["sim2real.media"], "detail": {"file": [{"suffix": ".png"}]}}""";

    // Each graded event, keyed by its probe id, and whether the pattern above selects it.
    private static readonly Case[] Cases =
    [
        new("nested-path", """{"file": "uploads/2026/cat.png"}""", true),
        new("suffix-alone", """{"file": ".png"}""", true),
        new("upper-case", """{"file": "cat.PNG"}""", false),
        new("suffix-mid-value", """{"file": "cat.png.txt"}""", false),
    ];

    private const string Warm = """{"file": "warm.png"}""";

    /// <summary>
    /// A rule whose pattern applies suffix .png delivers values ending in it, the bare suffix
    /// included, and not one in other letter case or with the suffix inside the value.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.suffix-pattern-delivers-only-values-ending-in-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsProbeBesideCatchAll.Run(ctx, new Spec(Check, Source, Kind, Pattern, Cases, Warm, "suffix"));
    }
}
