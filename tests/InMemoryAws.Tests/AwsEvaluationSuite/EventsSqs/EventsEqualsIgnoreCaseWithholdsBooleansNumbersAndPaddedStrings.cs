// Translated from behavioral/events__sqs/check_events_equals_ignore_case_withholds_booleans_numbers_and_padded_strings.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-equals-ignore-case-withholds-booleans-numbers-and-padded-strings</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsEqualsIgnoreCaseWithholdsBooleansNumbersAndPaddedStrings
{
    private const string Check = "events-equals-ignore-case-withholds-booleans-numbers-and-padded-strings";
    private const string DetailType = "Flag Raised";

    // Two case-folded string operands; the event values spell them as JSON non-strings or padded.
    private const string Matcher = """{"flag": [{"equals-ignore-case": "True"}, {"equals-ignore-case": "42"}]}""";

    private static readonly (string Case, string Body)[] Cases =
    [
        ("text-true", """{"flag": "tRUE"}"""),
        ("text-number", """{"flag": "42"}"""),
        ("json-boolean", """{"flag": true}"""),
        ("json-number", """{"flag": 42}"""),
        ("padded-text", """{"flag": " TRUE"}"""),
        ("longer-text", """{"flag": "truer"}"""),
    ];

    private static readonly HashSet<string> Delivered = ["text-true", "text-number"];

    /// <summary>
    /// equals-ignore-case compares string values only: a JSON true or 42 that spells the operand is
    /// withheld, as are padded and longer text, while the case-folded strings are delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-equals-ignore-case-withholds-booleans-numbers-and-padded-strings")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.xsvc.fold.");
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

        var probe = await EventsProbeAndTwin.Collect(ctx, setup, [.. Cases.Select(c => c.Case)], Delivered, "equals-ignore-case");
        Ensure(
            probe.Keys.ToHashSet().SetEquals(Delivered),
            $"the equals-ignore-case rule delivered {Repr(Sorted(probe.Keys))}; the set of case-folded string spellings is {Repr(Sorted(Delivered))}");
        foreach (var @case in Sorted(Delivered))
        {
            Ensure(EventsCaseSink.PyEqual(probe[@case]["detail"], Detail(@case)), $"the delivered detail of {Repr(@case)} was rewritten: {Repr(probe[@case]["detail"])}");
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
