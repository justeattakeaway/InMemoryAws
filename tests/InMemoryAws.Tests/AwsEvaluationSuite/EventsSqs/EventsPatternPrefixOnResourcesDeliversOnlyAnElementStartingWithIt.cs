// Translated from behavioral/events__sqs/check_events_pattern_prefix_on_resources_delivers_only_an_element_starting_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-pattern-prefix-on-resources-delivers-only-an-element-starting-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsPatternPrefixOnResourcesDeliversOnlyAnElementStartingWithIt
{
    private const string Check = "events-pattern-prefix-on-resources-delivers-only-an-element-starting-with-it";
    private const string Kind = "sim2real.resources-prefix";

    /// <summary>
    /// A prefix matcher on the resources array delivers an event when any one element starts with
    /// the operand, exactly or longer, and withholds one whose elements only contain it further in,
    /// differ in case or are absent; TestEventPattern gives the same verdicts.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-pattern-prefix-on-resources-delivers-only-an-element-starting-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sink = await Create(ctx, Check, "rpfx");
        var operand = $"{sink.QueueArn}/";
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray(sink.Source),
            ["detail-type"] = new JsonArray(Kind),
            ["resources"] = new JsonArray(new JsonObject { ["prefix"] = operand }),
        };
        await Route(ctx, sink, Check, "rpfx", pattern);

        // Each case lists the resources it is sent with; null sends the event with no resources.
        var cases = new (string Case, List<string>? Resources)[]
        {
            ("later-element", [sink.BusArn, $"{operand}orders"]),
            ("exact-operand", [operand]),
            ("contained-further-in", [$"{sink.BusArn}/{operand}"]),
            ("upper-case", [operand.ToUpperInvariant() + "orders"]),
            ("operand-minus-slash", [sink.QueueArn]),
            ("no-resources", null),
        };
        HashSet<string> matching = ["later-element", "exact-operand"];

        foreach (var (@case, resources) in cases)
        {
            var verdict = await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = Probe(ctx, sink, "6a7e1c2b-1111-4222-8333-444455556666", Kind, new JsonObject { ["case"] = @case }, [.. (resources ?? []).Select(r => (JsonNode)r)]),
            });
            Ensure(
                verdict.Result == matching.Contains(@case),
                $"TestEventPattern said {Repr(verdict.Result)} for case {Repr(@case)} with resources {Repr(resources)}; expected {Repr(matching.Contains(@case))}");
        }

        var entries = new List<PutEventsRequestEntry>();
        foreach (var (@case, resources) in cases)
        {
            var entry = new PutEventsRequestEntry { Source = sink.Source, DetailType = Kind, EventBusName = sink.Bus, Detail = Dumps(new JsonObject { ["case"] = @case }) };
            if (resources is not null)
            {
                entry.Resources = resources;
            }

            entries.Add(entry);
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest { Entries = entries });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        var arrived = await Arrivals(ctx, sink, matching, "matching");
        Ensure(
            arrived.Keys.ToHashSet().SetEquals(matching),
            $"delivered cases {Repr(Sorted(arrived.Keys))}; only {Repr(Sorted(matching))} have an element starting with the operand");

        foreach (var @case in Sorted(matching))
        {
            var env = arrived[@case];
            var sentResources = cases.First(c => c.Case == @case).Resources!;
            var got = env["resources"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
            Ensure(
                Sorted(got).SequenceEqual(Sorted(sentResources)),
                $"case {Repr(@case)} arrived with resources {Repr(env["resources"])}, sent {Repr(sentResources)}");
            var head = (env["source"]?.GetValue<string>(), env["detail-type"]?.GetValue<string>());
            Ensure(head == (sink.Source, Kind), $"case {Repr(@case)} arrived with source/detail-type {Repr(head)}");
        }
    }
}
