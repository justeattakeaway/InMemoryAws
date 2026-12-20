// Translated from behavioral/events/check_anything_but_prefix_list_withholds_every_value_under_a_listed_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsValueBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-prefix-list-withholds-every-value-under-a-listed-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButPrefixListWithholdsEveryValueUnderAListedPrefix
{
    private const string Check = "anything-but-prefix-list-withholds-every-value-under-a-listed-prefix";

    // detail.v of each published event, and whether a rule excluding the prefixes "init" and
    // "stop" must deliver it.
    private static readonly Case[] Cases =
    [
        new("exact-prefix", "\"init\"", false),
        new("under-first", "\"initializing\"", false),
        new("under-second", "\"stopped\"", false),
        new("array-all-under", """["init-a", "stop-b"]""", false),
        new("absent", null, false),
        new("outside", "\"running\"", true),
        new("upper-case", "\"INITIALIZING\"", true),
        new("prefix-inside", "\"re-init\"", true),
        new("shorter-than-prefix", "\"ini\"", true),
        new("array-one-outside", """["init-a", "running"]""", true),
    ];

    /// <summary>
    /// A rule excluding a list of prefixes withholds every value under any of them, an array whose
    /// elements all sit under one and an absent field, and still delivers the values that escape.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-prefix-list-withholds-every-value-under-a-listed-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsValueBesideCatchAll.Run(ctx, new Spec(
            Check, "ebabpl", "sim2real.ab-prefix-list.", """{"v": [{"anything-but": {"prefix": ["init", "stop"]}}]}""", Cases, "\"running\"", "anything-but prefix [init, stop]"));
    }
}
