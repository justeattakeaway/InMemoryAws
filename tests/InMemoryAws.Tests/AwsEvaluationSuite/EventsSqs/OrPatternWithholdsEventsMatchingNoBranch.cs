// Translated from behavioral/events__sqs/check_or_pattern_withholds_events_matching_no_branch.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsProbeBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.or-pattern-withholds-events-matching-no-branch</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrPatternWithholdsEventsMatchingNoBranch
{
    private const string Check = "or-pattern-withholds-events-matching-no-branch";
    private const string Source = "sim2real.orders";
    private const string Kind = "OrderPlaced";
    private const string Pattern = """{"source": ["sim2real.orders"], "detail": {"$or": [{"tier": ["gold"]}, {"amount": [{"numeric": [">", 100]}]}]}}""";

    // Each graded event, keyed by its probe id, and whether the pattern above selects it.
    private static readonly Case[] Cases =
    [
        new("first-branch", """{"tier": "gold", "amount": 5}""", true),
        new("second-branch", """{"tier": "silver", "amount": 250}""", true),
        new("both-branches", """{"tier": "gold", "amount": 250}""", true),
        new("neither-at-boundary", """{"tier": "silver", "amount": 100}""", false),
        new("tier-case-differs", """{"tier": "Gold", "amount": 7}""", false),
        new("amount-as-string", """{"tier": "silver", "amount": "250"}""", false),
    ];

    private const string Warm = """{"tier": "gold", "amount": 1}""";

    /// <summary>
    /// A rule whose $or pattern joins an equality branch and a numeric &gt; 100 branch withholds events
    /// matching neither, at the boundary, in other case or as a numeric string, and delivers the rest.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.or-pattern-withholds-events-matching-no-branch")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsProbeBesideCatchAll.Run(ctx, new Spec(Check, Source, Kind, Pattern, Cases, Warm, "$or"));
    }
}
