// Translated from behavioral/events/check_wildcard_archive_keeps_events_whose_object_array_leaf_the_glob_spans.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsSampleArchives;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.wildcard-archive-keeps-events-whose-object-array-leaf-the-glob-spans</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardArchiveKeepsEventsWhoseObjectArrayLeafTheGlobSpans
{
    private const string Check = "wildcard-archive-keeps-events-whose-object-array-leaf-the-glob-spans";

    private const string Glob = "/srv/*/log";

    // detail.items value -> whether {"items": {"path": [{"wildcard": GLOB}]}} holds for it.
    private static readonly Sample[] Samples =
    [
        new("second-object-fits", """[{"path": "/var/x/log"}, {"path": "/srv/a/log"}]""", true),
        new("star-spans-a-slash", """[{"path": "/srv/a/b/log"}]""", true),
        new("star-spans-nothing", """{"path": "/srv//log"}""", true),
        new("multibyte-segment", """[{"path": "/srv/\u65e5\u672c/log"}]""", true),
        new("no-object-fits", """[{"path": "/var/x/log"}, {"path": "/srv/a/logs"}]""", false),
        new("other-key-in-object", """[{"name": "/srv/a/log"}]""", false),
        new("leaf-one-level-deeper", """[{"inner": {"path": "/srv/a/log"}}]""", false),
        new("items-a-plain-string", "\"/srv/a/log\"", false),
    ];

    /// <summary>
    /// A wildcard on a leaf under an array of objects archives an event when one object's leaf
    /// fits the glob, its star spanning slashes, nothing or multibyte text, and no other event.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.wildcard-archive-keeps-events-whose-object-array-leaf-the-glob-spans")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var keep = Repr(Sorted(Samples.Where(s => s.Fits).Select(s => s.Name)));
        await EventsSampleArchives.Run(ctx, new Spec(
            Check, "wcobj", "g", "w", "items", "PathProbe", "00000000-0000-0000-0000-000000000002",
            """{"items": {"path": [{"wildcard": "/srv/*/log"}]}}""", Samples,
            new Wording(
                (matched, keepList) => $"TestEventPattern matched {Repr(matched)} for {ReprStr(Glob)}, expected {Repr(keepList)}",
                name => $"archive {name} reaching ENABLED",
                "pattern-less",
                k => $"the archives of {k} each holding their event",
                (now, _) => $"the archives held {Repr(Sorted(now.Where(kv => kv.Value != 0).Select(kv => kv.Key)))} (counts {Repr(now)}); " +
                    $"only {keep} carry an items[].path that {ReprStr(Glob)} spans")));
    }
}
