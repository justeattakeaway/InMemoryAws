// Translated from behavioral/events__sqs/check_events_null_pattern_on_a_nested_leaf_withholds_falsy_values_and_a_null_parent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-null-pattern-on-a-nested-leaf-withholds-falsy-values-and-a-null-parent</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsNullPatternOnANestedLeafWithholdsFalsyValuesAndANullParent
{
    private const string Check = "events-null-pattern-on-a-nested-leaf-withholds-falsy-values-and-a-null-parent";
    private const string DetailType = "Order Priced";

    // The leaf under test is detail.order.coupon; only a JSON null there is a match.
    private const string Matcher = """{"order": {"coupon": [null]}}""";

    private static readonly (string Case, string Body)[] Cases =
    [
        ("null-leaf", """{"order": {"coupon": null}}"""),
        ("false-leaf", """{"order": {"coupon": false}}"""),
        ("zero-leaf", """{"order": {"coupon": 0}}"""),
        ("null-parent", """{"order": null}"""),
        ("leaf-absent", """{"order": {"total": 1}}"""),
    ];

    private static readonly HashSet<string> Delivered = ["null-leaf"];

    /// <summary>
    /// A [null] matcher on a nested leaf delivers only the event whose leaf is JSON null; false,
    /// 0, a null parent object and an absent leaf are withheld while a source-only twin rule gets all.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-null-values.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-null-pattern-on-a-nested-leaf-withholds-falsy-values-and-a-null-parent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.xsvc.null.");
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

        var probe = await EventsProbeAndTwin.Collect(ctx, setup, [.. Cases.Select(c => c.Case)], Delivered, "[null]");
        Ensure(
            probe.Keys.ToHashSet().SetEquals(Delivered),
            $"the [null] rule delivered {Repr(Sorted(probe.Keys))}; only {Repr(Sorted(Delivered))} has a null leaf");
        var delivered = probe["null-leaf"];
        var head = (delivered["source"]?.GetValue<string>(), delivered["detail-type"]?.GetValue<string>());
        Ensure(head == (source, DetailType), $"the delivered envelope names another source or detail-type: {Repr(delivered)}");
        Ensure(EventsCaseSink.PyEqual(delivered["detail"], Detail("null-leaf")), $"the delivered detail was altered: {Repr(delivered["detail"])}");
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
