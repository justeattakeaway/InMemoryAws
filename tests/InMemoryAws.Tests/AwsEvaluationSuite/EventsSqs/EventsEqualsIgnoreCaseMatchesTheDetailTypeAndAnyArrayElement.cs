// Translated from behavioral/events__sqs/check_events_equals_ignore_case_matches_the_detail_type_and_any_array_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-equals-ignore-case-matches-the-detail-type-and-any-array-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsEqualsIgnoreCaseMatchesTheDetailTypeAndAnyArrayElement
{
    private const string Check = "events-equals-ignore-case-matches-the-detail-type-and-any-array-element";
    private const string DetailType = "Ticket Raised";

    // Each case: how its DetailType is cased against the operand, and its detail.
    private static readonly (string Case, string Form, string Body)[] Cases =
    [
        ("upper-type-array-hit", "upper", """{"labels": ["low", "URGENT"]}"""),
        ("same-type-array-hit", "same", """{"labels": ["urgent"]}"""),
        ("swapped-type-scalar", "swap", """{"labels": "uRgEnT"}"""),
        ("array-miss", "same", """{"labels": ["urgently", "low"]}"""),
        ("other-type", "other", """{"labels": ["urgent"]}"""),
    ];

    private static readonly HashSet<string> Delivered = ["upper-type-array-hit", "same-type-array-hit", "swapped-type-scalar"];

    /// <summary>
    /// equals-ignore-case delivers when the detail-type envelope field differs from the operand only in
    /// case and when any element of an array field case-folds to it; a near miss in either is withheld.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-equals-ignore-case-matches-the-detail-type-and-any-array-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.xsvc.case.");
        var setup = await EventsProbeAndTwin.Create(ctx, Check, source, new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail-type"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = DetailType.ToLowerInvariant() }),
            ["detail"] = new JsonObject { ["labels"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = "Urgent" }) },
        });

        var put = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. Cases.Select(c => new PutEventsRequestEntry { EventBusName = setup.Bus, Source = source, DetailType = Cased(DetailType, c.Form), Detail = Dumps(Detail(c.Case)) })],
        });
        Ensure(put.FailedEntryCount == 0, $"PutEvents failed entries: {EntriesRepr(put)}");

        var probe = await EventsProbeAndTwin.Collect(ctx, setup, [.. Cases.Select(c => c.Case)], Delivered, "equals-ignore-case");
        Ensure(
            probe.Keys.ToHashSet().SetEquals(Delivered),
            $"the equals-ignore-case rule delivered {Repr(Sorted(probe.Keys))}; the set folding to both operands is {Repr(Sorted(Delivered))}");
        foreach (var @case in Delivered)
        {
            var form = Cases.First(c => c.Case == @case).Form;
            var got = (probe[@case]["detail-type"], probe[@case]["detail"]);
            Ensure(
                got.Item1 is JsonValue v && v.TryGetValue<string>(out var type) && type == Cased(DetailType, form) && EventsCaseSink.PyEqual(got.Item2, Detail(@case)),
                $"{Repr(@case)} arrived as {Repr(got)}, not as sent");
        }
    }

    /// <summary>The DetailType an entry carries for <paramref name="form"/>.</summary>
    private static string Cased(string detailType, string form) => form switch
    {
        "upper" => detailType.ToUpperInvariant(),
        "same" => detailType,
        "swap" => new string([.. detailType.Select(ch => char.IsUpper(ch) ? char.ToLowerInvariant(ch) : char.ToUpperInvariant(ch))]),
        _ => detailType + " Again",
    };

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
