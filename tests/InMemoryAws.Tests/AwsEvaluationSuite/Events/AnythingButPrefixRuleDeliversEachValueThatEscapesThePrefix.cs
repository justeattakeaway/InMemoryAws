// Translated from behavioral/events/check_anything_but_prefix_rule_delivers_each_value_that_escapes_the_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsValueBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-prefix-rule-delivers-each-value-that-escapes-the-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButPrefixRuleDeliversEachValueThatEscapesThePrefix
{
    private const string Check = "anything-but-prefix-rule-delivers-each-value-that-escapes-the-prefix";

    // detail.v of each published event, and whether a rule excluding the prefix "tmp/" must
    // deliver it.
    private static readonly Case[] Cases =
    [
        new("empty", "\"\"", true),
        new("prefix-of-prefix", "\"tmp\"", true),
        new("other-case", "\"TMP/a\"", true),
        new("infix", "\"a/tmp/b\"", true),
        new("number", "7", true),
        new("null", "null", true),
        new("true", "true", true),
        new("empty-array", "[]", false),
        new("under", "\"tmp/a\"", false),
        new("exact", "\"tmp/\"", false),
    ];

    /// <summary>
    /// A rule excluding the prefix "tmp/" delivers every value not starting with it: the empty
    /// string, a shorter or recased string, an infix match and non-string scalars.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-prefix-rule-delivers-each-value-that-escapes-the-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsValueBesideCatchAll.Run(ctx, new Spec(
            Check, "ebabp", "sim2real.ab-prefix.", """{"v": [{"anything-but": {"prefix": "tmp/"}}]}""", Cases, "\"var/a\"", "anything-but prefix tmp/"));
    }
}
