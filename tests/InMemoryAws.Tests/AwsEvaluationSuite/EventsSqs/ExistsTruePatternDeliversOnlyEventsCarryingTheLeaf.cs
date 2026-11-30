// Translated from behavioral/events__sqs/check_exists_true_pattern_delivers_only_events_carrying_the_leaf.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsProbeBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.exists-true-pattern-delivers-only-events-carrying-the-leaf</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsTruePatternDeliversOnlyEventsCarryingTheLeaf
{
    private const string Check = "exists-true-pattern-delivers-only-events-carrying-the-leaf";
    private const string Source = "sim2real.checkout";
    private const string Kind = "BasketPriced";
    private const string Pattern = """{"source": ["sim2real.checkout"], "detail": {"coupon": [{"exists": true}]}}""";

    // Each graded event, keyed by its probe id, and whether the pattern above selects it.
    private static readonly Case[] Cases =
    [
        new("leaf-string", """{"coupon": "SAVE10"}""", true),
        new("leaf-empty-string", """{"coupon": ""}""", true),
        new("field-absent", """{"basket": "b-1"}""", false),
        new("object-not-leaf", """{"coupon": {"code": "SAVE10"}}""", false),
    ];

    private const string Warm = """{"coupon": "WARM"}""";

    /// <summary>
    /// A rule whose pattern tests a detail leaf with exists:true delivers the events carrying that
    /// leaf, an empty string included, and not one lacking it or holding an object there.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.exists-true-pattern-delivers-only-events-carrying-the-leaf")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsProbeBesideCatchAll.Run(ctx, new Spec(Check, Source, Kind, Pattern, Cases, Warm, "exists:true"));
    }
}
