// Translated from behavioral/events/check_prefix_ignore_case_archive_withholds_values_that_only_resemble_the_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsSampleArchives;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.prefix-ignore-case-archive-withholds-values-that-only-resemble-the-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrefixIgnoreCaseArchiveWithholdsValuesThatOnlyResembleTheOperand
{
    private const string Check = "prefix-ignore-case-archive-withholds-values-that-only-resemble-the-operand";

    private const string Operand = "EventB";

    // detail.svc value -> whether {"prefix": {"equals-ignore-case": "EventB"}} holds for it.
    private static readonly Sample[] Samples =
    [
        new("lower", "\"eventbridge\"", true),
        new("upper", "\"EVENTBRIDGE\"", true),
        new("exact", "\"EventB\"", true),
        new("array-one-fits", """["xx", "eventbX"]""", true),
        new("shorter-than-operand", "\"Event\"", false),
        new("operand-inside", "\"my-eventbridge\"", false),
        new("empty-string", "\"\"", false),
        new("number", "5", false),
        new("null", "null", false),
        new("array-none-fits", """["xx", "yy"]""", false),
    ];

    /// <summary>
    /// A prefix with equals-ignore-case keeps only values starting with the operand in any casing;
    /// a shorter value, an inner occurrence, an empty string, a number or null is never archived.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.prefix-ignore-case-archive-withholds-values-that-only-resemble-the-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var keep = Repr(Sorted(Samples.Where(s => s.Fits).Select(s => s.Name)));
        await EventsSampleArchives.Run(ctx, new Spec(
            Check, "pic", "f", "a", "svc", "SvcProbe", "00000000-0000-0000-0000-000000000001",
            """{"svc": [{"prefix": {"equals-ignore-case": "EventB"}}]}""", Samples,
            new Wording(
                (matched, keepList) => $"TestEventPattern matched {Repr(matched)}, expected {Repr(keepList)}",
                name => $"archive {name} ENABLED",
                "unfiltered",
                k => $"the per-sample archives of {k} each counting their event",
                (counts, want) => $"per-sample archive counts {Repr(counts)}, expected {Repr(want)}: only {keep} start with {ReprStr(Operand)} in some casing")));
    }
}
