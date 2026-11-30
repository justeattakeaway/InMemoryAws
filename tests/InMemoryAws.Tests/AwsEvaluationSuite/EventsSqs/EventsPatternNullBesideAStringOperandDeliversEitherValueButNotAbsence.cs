// Translated from behavioral/events__sqs/check_events_pattern_null_beside_a_string_operand_delivers_either_value_but_not_absence.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-pattern-null-beside-a-string-operand-delivers-either-value-but-not-absence</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsPatternNullBesideAStringOperandDeliversEitherValueButNotAbsence
{
    private const string Check = "events-pattern-null-beside-a-string-operand-delivers-either-value-but-not-absence";
    private const string Kind = "sim2real.null-operand";

    // detail.owner per case (null leaves the key out); the rule lists [null, "ops"].
    private static readonly (string Case, string? Owner)[] Cases =
    [
        ("json-null", "null"),
        ("listed-string", "\"ops\""),
        ("null-in-array", """["dev", null]"""),
        ("other-string", "\"dev\""),
        ("string-null", "\"null\""),
        ("empty-string", "\"\""),
        ("empty-array", "[]"),
        ("absent", null),
    ];

    private static readonly HashSet<string> Delivered = ["json-null", "listed-string", "null-in-array"];

    /// <summary>
    /// A null operand listed beside a string delivers a field that is JSON null, the string, or an
    /// array holding null, with null intact in the delivered detail; a missing field, "null", "" and
    /// [] are withheld, and TestEventPattern gives the same verdicts.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-pattern-null-beside-a-string-operand-delivers-either-value-but-not-absence")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sink = await Create(ctx, Check, "null");
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray(sink.Source),
            ["detail-type"] = new JsonArray(Kind),
            ["detail"] = new JsonObject { ["owner"] = new JsonArray(null, "ops") },
        };
        await Route(ctx, sink, Check, "null", pattern);

        foreach (var (@case, _) in Cases)
        {
            var verdict = await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = Probe(ctx, sink, "5d1f3b7c-4444-4555-8666-777788889999", Kind, Detail(@case)),
            });
            Ensure(
                verdict.Result == Delivered.Contains(@case),
                $"TestEventPattern said {Repr(verdict.Result)} for detail {Repr(Detail(@case))}; expected {Repr(Delivered.Contains(@case))}");
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. Cases.Select(c => new PutEventsRequestEntry { Source = sink.Source, DetailType = Kind, EventBusName = sink.Bus, Detail = Dumps(Detail(c.Case)) })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        var arrived = await Arrivals(ctx, sink, Delivered, "matching");
        Ensure(
            arrived.Keys.ToHashSet().SetEquals(Delivered),
            $"delivered cases {Repr(Sorted(arrived.Keys))}; only {Repr(Sorted(Delivered))} carry null or 'ops'");

        foreach (var @case in Sorted(Delivered))
        {
            var got = arrived[@case]["detail"];
            Ensure(PyEqual(got, Detail(@case)), $"case {Repr(@case)} arrived with detail {Repr(got)}, sent {Repr(Detail(@case))}");
        }
    }

    private static JsonObject Detail(string @case)
    {
        var owner = Cases.First(c => c.Case == @case).Owner;
        var detail = new JsonObject { ["case"] = @case };
        if (owner is not null)
        {
            detail["owner"] = JsonNode.Parse(owner);
        }

        return detail;
    }
}
