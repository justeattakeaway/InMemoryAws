// Translated from behavioral/events/check_anything_but_suffix_rule_delivers_strings_not_ending_in_the_suffix_and_withholds_those_that_do.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsMarkedCasesBesideTwin;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-suffix-rule-delivers-strings-not-ending-in-the-suffix-and-withholds-those-that-do</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButSuffixRuleDeliversStringsNotEndingInTheSuffixAndWithholdsThoseThatDo
{
    private const string Check = "anything-but-suffix-rule-delivers-strings-not-ending-in-the-suffix-and-withholds-those-that-do";
    private const string Operand = """{"anything-but": {"suffix": ".tmp"}}""";

    // (label, detail fields beside the marker, whether the pattern matches)
    private static readonly Case[] Cases =
    [
        new("other-extension", """{"file": "draft.txt"}""", true),
        new("suffix-in-upper-case", """{"file": "DRAFT.TMP"}""", true),
        new("suffix-without-dot", """{"file": "tmp"}""", true),
        new("suffix-not-at-end", """{"file": ".tmp.bak"}""", true),
        new("empty-string", """{"file": ""}""", true),
        new("array-with-escaping-element", """{"file": ["draft.tmp", "draft.txt"]}""", true),
        new("ends-with-suffix", """{"file": "draft.tmp"}""", false),
        new("equals-suffix", """{"file": ".tmp"}""", false),
        new("array-all-ending-in-suffix", """{"file": ["a.tmp", "b.tmp"]}""", false),
    ];

    /// <summary>
    /// A rule with `anything-but` `suffix` delivers a string that does not end with the suffix,
    /// compared case-sensitively and in any array element, and withholds one that does.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-suffix-rule-delivers-strings-not-ending-in-the-suffix-and-withholds-those-that-do")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsMarkedCasesBesideTwin.Run(ctx, new Spec(Check, "absfx", "sim2real-file-stored", Operand, """{"file": [{"anything-but": {"suffix": ".tmp"}}]}""", Cases));
    }
}
