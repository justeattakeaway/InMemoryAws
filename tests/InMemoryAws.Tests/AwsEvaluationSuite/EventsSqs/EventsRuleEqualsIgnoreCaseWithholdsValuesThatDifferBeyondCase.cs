// Translated from behavioral/events__sqs/check_events_rule_equals_ignore_case_withholds_values_that_differ_beyond_case.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRuleBesideControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-rule-equals-ignore-case-withholds-values-that-differ-beyond-case</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsRuleEqualsIgnoreCaseWithholdsValuesThatDifferBeyondCase
{
    private const string Check = "events-rule-equals-ignore-case-withholds-values-that-differ-beyond-case";

    // The pattern's matcher, applied under the run's own source.
    private const string Matcher = """{"detail": {"status": [{"equals-ignore-case": "order-shipped"}]}}""";

    // case label -> (detail fields beside the label, whether the matcher accepts the event)
    private static readonly Case[] Cases =
    [
        new("upper-case", """{"status": "ORDER-SHIPPED"}""", true),
        new("mixed-case", """{"status": "Order-Shipped"}""", true),
        new("longer", """{"status": "order-shipped-late"}""", false),
        new("shorter", """{"status": "order-shippe"}""", false),
        new("space-for-hyphen", """{"status": "order shipped"}""", false),
        new("leading-space", """{"status": " ORDER-SHIPPED"}""", false),
        new("inside-array", """{"status": ["Order-Shipped", "x"]}""", true),
        new("not-in-array", """{"status": ["order-shipped-late"]}""", false),
    ];

    /// <summary>
    /// A rule with equals-ignore-case withholds events whose value differs by more than letter case
    /// (longer, shorter, another separator, a leading space) while it delivers casing variants and an
    /// array holding one, and TestEventPattern gives the same verdict for each event.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-rule-equals-ignore-case-withholds-values-that-differ-beyond-case")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsRuleBesideControl.Run(ctx, new Spec(Check, "eic", "sim2real.ignorecase-", "order report", Parse(Matcher), Cases, "rule"));
    }
}
