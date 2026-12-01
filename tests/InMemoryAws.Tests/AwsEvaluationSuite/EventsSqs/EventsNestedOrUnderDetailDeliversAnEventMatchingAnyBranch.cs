// Translated from behavioral/events__sqs/check_events_nested_or_under_detail_delivers_an_event_matching_any_branch.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-nested-or-under-detail-delivers-an-event-matching-any-branch</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsNestedOrUnderDetailDeliversAnEventMatchingAnyBranch
{
    private const string Check = "events-nested-or-under-detail-delivers-an-event-matching-any-branch";
    private const string DetailType = "Stock Counted";

    // $or nested inside detail: a numeric range on one field, or a prefix on another.
    private const string Matcher = """{"$or": [{"count": [{"numeric": [">", 0, "<=", 5]}]}, {"zone": [{"prefix": "eu-"}]}]}""";

    private static readonly (string Case, string Body)[] Cases =
    [
        ("range-inside", """{"count": 3}"""),
        ("range-upper-bound", """{"count": 5}"""),
        ("prefix-branch", """{"zone": "eu-central"}"""),
        ("both-branches", """{"count": 1, "zone": "eu-north"}"""),
        ("neither-branch", """{"count": 6, "zone": "us-east"}"""),
        ("range-lower-bound", """{"count": 0}"""),
        ("count-as-text", """{"count": "3"}"""),
    ];

    private static readonly HashSet<string> Delivered = ["prefix-branch", "range-upper-bound", "range-inside", "both-branches"];

    /// <summary>
    /// An $or nested under detail delivers each event that satisfies any one branch, numeric or prefix,
    /// and withholds one satisfying none, a count on the excluded bound or a count sent as text.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-nested-or-under-detail-delivers-an-event-matching-any-branch")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.xsvc.or.");
        var setup = await EventsProbeAndTwin.Create(ctx, Check, source, new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail-type"] = new JsonArray(DetailType),
            ["detail"] = Parse(Matcher),
        });

        var put = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. Cases.Select(c => new PutEventsRequestEntry { EventBusName = setup.Bus, Source = source, DetailType = DetailType, Detail = Dumps(Detail(c.Case)) })],
        });
        Ensure(put.FailedEntryCount == 0, $"PutEvents failed entries: {EntriesRepr(put)}");

        var probe = await EventsProbeAndTwin.Collect(ctx, setup, [.. Cases.Select(c => c.Case)], Delivered, "nested $or");
        Ensure(
            probe.Keys.ToHashSet().SetEquals(Delivered),
            $"the nested $or rule delivered {Repr(Sorted(probe.Keys))}; the set satisfying a branch is {Repr(Sorted(Delivered))}");
        foreach (var @case in Sorted(Delivered))
        {
            Ensure(EventsCaseSink.PyEqual(probe[@case]["detail"], Detail(@case)), $"the delivered detail of {Repr(@case)} was altered: {Repr(probe[@case]["detail"])}");
        }
    }

    /// <summary><c>{"case": case, **body}</c>.</summary>
    private static JsonObject Detail(string @case)
    {
        var detail = new JsonObject { ["case"] = @case };
        foreach (var (key, value) in Parse(Cases.First(c => c.Case == @case).Body))
        {
            detail[key] = value?.DeepClone();
        }

        return detail;
    }
}
