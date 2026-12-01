// Translated from behavioral/events__sqs/check_events_rule_prefix_withholds_values_that_do_not_start_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRuleBesideControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-rule-prefix-withholds-values-that-do-not-start-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsRulePrefixWithholdsValuesThatDoNotStartWithIt
{
    private const string Check = "events-rule-prefix-withholds-values-that-do-not-start-with-it";

    // The pattern's matcher, applied under the run's own source.
    private const string Matcher = """{"detail": {"region": [{"prefix": "us-"}]}}""";

    // case label -> (detail fields beside the label, whether the matcher accepts the event)
    private static readonly Case[] Cases =
    [
        new("starts-with", """{"region": "us-west-2"}""", true),
        new("equal-to-operand", """{"region": "us-"}""", true),
        new("other-start", """{"region": "eu-west-1"}""", false),
        new("upper-case-start", """{"region": "US-west-2"}""", false),
        new("operand-inside", """{"region": "xus-west-2"}""", false),
        new("shorter-than-operand", """{"region": "us"}""", false),
        new("empty-string", """{"region": ""}""", false),
    ];

    /// <summary>
    /// A rule with a prefix matcher withholds every event whose value does not begin with the
    /// operand (another start, other casing, the operand mid-string, a shorter or empty value) while
    /// it delivers the legal neighbours, and TestEventPattern gives the same verdict for each event.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-rule-prefix-withholds-values-that-do-not-start-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsRuleBesideControl.Run(ctx, new Spec(Check, "pfx", "sim2real.prefix-", "region report", Parse(Matcher), Cases, "rule"));
    }
}
