// Translated from behavioral/events__sqs/check_events_pattern_prefix_never_delivers_a_number_or_container_whose_digits_start_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-pattern-prefix-never-delivers-a-number-or-container-whose-digits-start-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsPatternPrefixNeverDeliversANumberOrContainerWhoseDigitsStartWithIt
{
    private const string Check = "events-pattern-prefix-never-delivers-a-number-or-container-whose-digits-start-with-it";
    private const string Kind = "sim2real.prefix-types";

    // detail.code per case; the rule asks for a code beginning with "12".
    private static readonly (string Case, string Code)[] Cases =
    [
        ("string-code", "\"123\""),
        ("string-in-array", """[7, "129"]"""),
        ("number-code", "123"),
        ("numbers-in-array", "[120, 121]"),
        ("decimal-code", "12.5"),
        ("boolean-code", "true"),
        ("object-code", """{"value": "123"}"""),
    ];

    private static readonly HashSet<string> Delivered = ["string-code", "string-in-array"];

    /// <summary>
    /// A string prefix matcher never delivers a number, boolean or object, even one whose digits
    /// begin with the operand, while a string value, alone or inside an array, starting with it is
    /// delivered; TestEventPattern gives the same verdicts.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-pattern-prefix-never-delivers-a-number-or-container-whose-digits-start-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sink = await Create(ctx, Check, "ptyp");
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray(sink.Source),
            ["detail-type"] = new JsonArray(Kind),
            ["detail"] = new JsonObject { ["code"] = new JsonArray(new JsonObject { ["prefix"] = "12" }) },
        };
        await Route(ctx, sink, Check, "ptyp", pattern);

        foreach (var (@case, code) in Cases)
        {
            var verdict = await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = Probe(ctx, sink, "0b9d2f4e-2222-4333-8444-555566667777", Kind, Detail(@case, code)),
            });
            Ensure(
                verdict.Result == Delivered.Contains(@case),
                $"TestEventPattern said {Repr(verdict.Result)} for code {Repr(JsonNode.Parse(code))}; expected {Repr(Delivered.Contains(@case))}");
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. Cases.Select(c => new PutEventsRequestEntry { Source = sink.Source, DetailType = Kind, EventBusName = sink.Bus, Detail = Dumps(Detail(c.Case, c.Code)) })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        var arrived = await Arrivals(ctx, sink, Delivered, "string");
        var leaked = Sorted(arrived.Keys.Where(c => !Delivered.Contains(c)));
        Ensure(
            leaked.Count == 0,
            $"prefix '12' delivered non-string codes {Repr(leaked.Select(c => (c, JsonNode.Parse(Cases.First(x => x.Case == c).Code))).ToList())}");

        foreach (var @case in Sorted(Delivered))
        {
            var got = arrived[@case]["detail"]!["code"];
            var code = JsonNode.Parse(Cases.First(x => x.Case == @case).Code);
            Ensure(PyEqual(got, code), $"case {Repr(@case)} arrived with code {Repr(got)}, sent {Repr(code)}");
        }
    }

    private static JsonObject Detail(string @case, string code) => new() { ["case"] = @case, ["code"] = JsonNode.Parse(code) };
}
