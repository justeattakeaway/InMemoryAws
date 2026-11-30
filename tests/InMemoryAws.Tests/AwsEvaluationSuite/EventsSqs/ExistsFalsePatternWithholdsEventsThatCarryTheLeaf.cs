// Translated from behavioral/events__sqs/check_exists_false_pattern_withholds_events_that_carry_the_leaf.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsProbeBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.exists-false-pattern-withholds-events-that-carry-the-leaf</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsFalsePatternWithholdsEventsThatCarryTheLeaf
{
    private const string Check = "exists-false-pattern-withholds-events-that-carry-the-leaf";
    private const string Source = "sim2real.checkout";
    private const string Kind = "BasketPriced";
    private const string Pattern = """{"source": ["sim2real.checkout"], "detail": {"coupon": [{"exists": false}]}}""";

    // Each graded event, keyed by its probe id, and whether the pattern above selects it.
    private static readonly Case[] Cases =
    [
        new("field-absent", """{"basket": "b-1"}""", true),
        new("leaf-string", """{"coupon": "SAVE10"}""", false),
        new("leaf-number", """{"coupon": 0}""", false),
        new("leaf-empty-string", """{"coupon": ""}""", false),
    ];

    private const string Warm = """{"basket": "b-warm"}""";

    /// <summary>
    /// A rule whose pattern tests a detail leaf with exists:false withholds every event carrying
    /// that leaf, as a string, a zero or an empty string, while the event lacking it is delivered.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.exists-false-pattern-withholds-events-that-carry-the-leaf")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsProbeBesideCatchAll.Run(ctx, new Spec(Check, Source, Kind, Pattern, Cases, Warm, "exists:false"));
    }
}
