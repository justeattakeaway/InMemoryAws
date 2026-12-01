// Translated from behavioral/events__sqs/check_events_suffix_withholds_numbers_unmatched_arrays_and_trailing_whitespace.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-suffix-withholds-numbers-unmatched-arrays-and-trailing-whitespace</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsSuffixWithholdsNumbersUnmatchedArraysAndTrailingWhitespace
{
    private const string Check = "events-suffix-withholds-numbers-unmatched-arrays-and-trailing-whitespace";
    private const string DetailType = "Build Finished";

    // suffix applies to string values; an array matches when any element ends with the operand.
    private const string Matcher = """{"build": [{"suffix": "25"}]}""";

    private static readonly (string Case, string Body)[] Cases =
    [
        ("text-ends", """{"build": "release-125"}"""),
        ("array-element-ends", """{"build": ["release-152", "release-225"]}"""),
        ("json-number", """{"build": 125}"""),
        ("array-none-ends", """{"build": ["release-252", "release-250"]}"""),
        ("trailing-space", """{"build": "release-125 "}"""),
        ("object-value", """{"build": {"id": "release-125"}}"""),
    ];

    private static readonly HashSet<string> Delivered = ["text-ends", "array-element-ends"];

    /// <summary>
    /// suffix matches string values only: a number ending in the digits, an array with no element
    /// ending in it, trailing whitespace and an object value are withheld; their string neighbours deliver.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-suffix-withholds-numbers-unmatched-arrays-and-trailing-whitespace")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.xsvc.suffix.");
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

        var probe = await EventsProbeAndTwin.Collect(ctx, setup, [.. Cases.Select(c => c.Case)], Delivered, "suffix");
        Ensure(
            probe.Keys.ToHashSet().SetEquals(Delivered),
            $"the suffix rule delivered {Repr(Sorted(probe.Keys))}; the set with a string ending in the operand is {Repr(Sorted(Delivered))}");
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
