// Translated from behavioral/events/check_anything_but_wildcard_list_delivers_each_value_no_glob_spans.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsValueBesideCatchAll;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-wildcard-list-delivers-each-value-no-glob-spans</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButWildcardListDeliversEachValueNoGlobSpans
{
    private const string Check = "anything-but-wildcard-list-delivers-each-value-no-glob-spans";

    // detail.v of each published event, and whether a rule excluding the globs "*/lib/*" and
    // "*.tmp" must deliver it.
    private static readonly Case[] Cases =
    [
        new("plain-path", "\"/usr/share/a\"", true),
        new("other-case", "\"/usr/LIB/a\"", true),
        new("no-leading-slash", "\"lib/a\"", true),
        new("suffix-beyond", "\"a.tmp.bak\"", true),
        new("array-one-escapes", """["/x/lib/a", "/x/bin/b"]""", true),
        new("number", "7", true),
        new("spanned-lib", "\"/usr/lib/a\"", false),
        new("stars-match-empty", "\"/lib/\"", false),
        new("spanned-tmp", "\"a.tmp\"", false),
        new("array-all-spanned", """["/x/lib/a", "b.tmp"]""", false),
    ];

    /// <summary>
    /// A rule excluding a list of globs delivers every value no glob spans (a recased, unanchored
    /// or extended path, an array with one escaping element) and withholds what one spans.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-wildcard-list-delivers-each-value-no-glob-spans")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsValueBesideCatchAll.Run(ctx, new Spec(
            Check, "ebabw", "sim2real.ab-wildcard.", """{"v": [{"anything-but": {"wildcard": ["*/lib/*", "*.tmp"]}}]}""", Cases, "\"/usr/share/a\"", "anything-but wildcard [*/lib/*, *.tmp]"));
    }
}
