// Translated from behavioral/events__sqs/check_events_rule_anything_but_string_list_delivers_every_other_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRuleBesideControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-rule-anything-but-string-list-delivers-every-other-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsRuleAnythingButStringListDeliversEveryOtherValue
{
    private const string Check = "events-rule-anything-but-string-list-delivers-every-other-value";

    // The pattern's matcher, applied under the run's own source.
    private const string Matcher = """{"detail": {"state": [{"anything-but": ["stopped", "overloaded"]}]}}""";

    // case label -> (detail fields beside the label, whether the matcher accepts the event)
    private static readonly Case[] Cases =
    [
        new("running", """{"state": "running"}""", true),
        new("pending", """{"state": "pending"}""", true),
        new("other-casing", """{"state": "Stopped"}""", true),
        new("listed-first", """{"state": "stopped"}""", false),
        new("listed-second", """{"state": "overloaded"}""", false),
        new("field-absent", """{"phase": "running"}""", false),
    ];

    /// <summary>
    /// A rule with anything-but over a string list delivers every event whose value is outside the
    /// list, casing variants included, withholds listed values and an absent field, and
    /// TestEventPattern gives the same verdict for each event.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-rule-anything-but-string-list-delivers-every-other-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsRuleBesideControl.Run(ctx, new Spec(Check, "ab", "sim2real.antibut-", "state report", Parse(Matcher), Cases, "anything-but rule"));
    }
}
