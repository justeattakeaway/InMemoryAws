// Translated from behavioral/events__sqs/check_events_rule_prefix_matches_only_string_values_of_each_json_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRuleBesideControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-rule-prefix-matches-only-string-values-of-each-json-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsRulePrefixMatchesOnlyStringValuesOfEachJsonType
{
    private const string Check = "events-rule-prefix-matches-only-string-values-of-each-json-type";

    // The pattern's matcher, applied under the run's own source.
    private const string Matcher = """{"detail": {"code": [{"prefix": "12"}]}}""";

    // case label -> (detail fields beside the label, whether the matcher accepts the event)
    private static readonly Case[] Cases =
    [
        new("string", """{"code": "123"}""", true),
        new("string-equal", """{"code": "12"}""", true),
        new("number", """{"code": 123}""", false),
        new("null", """{"code": null}""", false),
        new("boolean", """{"code": true}""", false),
        new("array-with-match", """{"code": ["x", "129"]}""", true),
        new("array-without-match", """{"code": ["x", "912"]}""", false),
        new("array-of-numbers", """{"code": [123, 12]}""", false),
    ];

    /// <summary>
    /// A rule with a prefix matcher delivers a string value starting with the operand and an array
    /// holding one, and withholds a number, null, a boolean and an array without such a string, with
    /// TestEventPattern giving the same verdict for each event.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-rule-prefix-matches-only-string-values-of-each-json-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsRuleBesideControl.Run(ctx, new Spec(Check, "pft", "sim2real.prefixtypes-", "code report", Parse(Matcher), Cases, "rule"));
    }
}
