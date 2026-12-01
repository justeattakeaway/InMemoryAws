// Translated from behavioral/events__sqs/check_events_pattern_wildcard_on_an_array_field_delivers_when_one_element_fits.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-pattern-wildcard-on-an-array-field-delivers-when-one-element-fits</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsPatternWildcardOnAnArrayFieldDeliversWhenOneElementFits
{
    private const string Check = "events-pattern-wildcard-on-an-array-field-delivers-when-one-element-fits";
    private const string Kind = "sim2real.wildcard-array";

    // detail.keys per case; the rule asks for a key shaped logs/*.gz.
    private static readonly (string Case, string Keys)[] Cases =
    [
        ("last-of-three", """["readme.txt", "img/a.png", "logs/2026/01/app.gz"]"""),
        ("first-of-two", """["logs/app.gz", "logs/app.gzip"]"""),
        ("lone-string", "\"logs/app.gz\""),
        ("near-misses", """["logs/app.gzip", "old/logs/app.gz", "Logs/app.gz"]"""),
        ("empty-array", "[]"),
        ("numbers", "[1, 2]"),
    ];

    private static readonly HashSet<string> Delivered = ["last-of-three", "first-of-two", "lone-string"];

    /// <summary>
    /// A wildcard matcher on an array-valued field delivers the event when any one element fits the
    /// anchored pattern, and the delivered array is the one sent; arrays whose elements all miss, and
    /// an empty or numeric array, are withheld, with TestEventPattern agreeing.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-pattern-wildcard-on-an-array-field-delivers-when-one-element-fits")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sink = await Create(ctx, Check, "wcar");
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray(sink.Source),
            ["detail-type"] = new JsonArray(Kind),
            ["detail"] = new JsonObject { ["keys"] = new JsonArray(new JsonObject { ["wildcard"] = "logs/*.gz" }) },
        };
        await Route(ctx, sink, Check, "wcar", pattern);

        foreach (var (@case, keys) in Cases)
        {
            var verdict = await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = Probe(ctx, sink, "3c5e7a9b-3333-4444-8555-666677778888", Kind, Detail(@case, keys)),
            });
            Ensure(
                verdict.Result == Delivered.Contains(@case),
                $"TestEventPattern said {Repr(verdict.Result)} for keys {Repr(JsonNode.Parse(keys))}; expected {Repr(Delivered.Contains(@case))}");
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. Cases.Select(c => new PutEventsRequestEntry { Source = sink.Source, DetailType = Kind, EventBusName = sink.Bus, Detail = Dumps(Detail(c.Case, c.Keys)) })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        var arrived = await Arrivals(ctx, sink, Delivered, "fitting");
        Ensure(
            arrived.Keys.ToHashSet().SetEquals(Delivered),
            $"delivered cases {Repr(Sorted(arrived.Keys))}; only {Repr(Sorted(Delivered))} hold a key fitting logs/*.gz");

        foreach (var @case in Sorted(Delivered))
        {
            var got = arrived[@case]["detail"]!["keys"];
            var keys = JsonNode.Parse(Cases.First(x => x.Case == @case).Keys);
            Ensure(PyEqual(got, keys), $"case {Repr(@case)} arrived with keys {Repr(got)}, sent {Repr(keys)}");
        }
    }

    private static JsonObject Detail(string @case, string keys) => new() { ["case"] = @case, ["keys"] = JsonNode.Parse(keys) };
}
