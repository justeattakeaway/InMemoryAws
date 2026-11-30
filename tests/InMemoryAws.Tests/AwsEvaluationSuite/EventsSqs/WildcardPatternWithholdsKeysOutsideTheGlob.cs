// Translated from behavioral/events__sqs/check_wildcard_pattern_withholds_keys_outside_the_glob.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsProbeBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.wildcard-pattern-withholds-keys-outside-the-glob</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardPatternWithholdsKeysOutsideTheGlob
{
    private const string Check = "wildcard-pattern-withholds-keys-outside-the-glob";
    private const string Source = "sim2real.storage";
    private const string Kind = "ObjectLanded";
    private const string Pattern = """{"source": ["sim2real.storage"], "detail": {"key": [{"wildcard": "inbox/*.csv"}]}}""";

    // Each graded event, keyed by its probe id, and whether the pattern above selects it.
    private static readonly Case[] Cases =
    [
        new("star-spans-slashes", """{"key": "inbox/2026/q3/report.csv"}""", true),
        new("star-matches-nothing", """{"key": "inbox/.csv"}""", true),
        new("trailing-characters", """{"key": "inbox/report.csv.bak"}""", false),
        new("other-prefix", """{"key": "outbox/report.csv"}""", false),
        new("case-differs", """{"key": "Inbox/report.csv"}""", false),
    ];

    private const string Warm = """{"key": "inbox/warm.csv"}""";

    /// <summary>
    /// A rule whose wildcard pattern inbox/*.csv withholds keys with trailing characters, another
    /// prefix or other letter case, while keys the star spans, slashes or nothing, are delivered.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.wildcard-pattern-withholds-keys-outside-the-glob")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsProbeBesideCatchAll.Run(ctx, new Spec(Check, Source, Kind, Pattern, Cases, Warm, "wildcard"));
    }
}
