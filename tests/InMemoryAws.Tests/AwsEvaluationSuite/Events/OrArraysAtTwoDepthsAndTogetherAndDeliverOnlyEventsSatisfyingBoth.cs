// Translated from behavioral/events/check_or_arrays_at_two_depths_and_together_and_deliver_only_events_satisfying_both.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.or-arrays-at-two-depths-and-together-and-deliver-only-events-satisfying-both</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrArraysAtTwoDepthsAndTogetherAndDeliverOnlyEventsSatisfyingBoth
{
    private const string Check = "or-arrays-at-two-depths-and-together-and-deliver-only-events-satisfying-both";

    // case -> (detail-type, detail, expected). The top-level $or wants detail-type "Alpha" or no
    // detail.flag; the $or inside detail wants n > 10 or ip inside 10.0.0.0/8. Both must hold.
    private static readonly (string Case, string DetailType, string Detail, bool Expected)[] Cases =
    [
        ("alpha-number", "Alpha", """{"n": 11}""", true),
        ("alpha-address", "Alpha", """{"ip": "10.1.2.3"}""", true),
        ("beta-unflagged-number", "Beta", """{"n": 11}""", true),
        ("alpha-both-inner", "Alpha", """{"n": 50, "ip": "10.9.9.9"}""", true),
        ("beta-flagged-number", "Beta", """{"flag": "on", "n": 11}""", false),
        ("alpha-neither-inner", "Alpha", """{"n": 5, "ip": "192.0.2.1"}""", false),
        ("beta-flagged-address", "Beta", """{"flag": "on", "ip": "10.0.0.1"}""", false),
        ("beta-unflagged-neither", "Beta", """{"n": 10}""", false),
    ];

    /// <summary><c>{"case": case, **detail}</c>.</summary>
    private static JsonObject CaseDetail(string @case, string detail)
    {
        var result = new JsonObject { ["case"] = @case };
        foreach (var (key, value) in Parse(detail))
        {
            result[key] = value?.DeepClone();
        }

        return result;
    }

    /// <summary>
    /// A top-level $or and a $or inside detail are ANDed: an event is delivered only when one
    /// branch of each holds, and TestEventPattern agrees for every combination.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.or-arrays-at-two-depths-and-together-and-deliver-only-events-satisfying-both")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var sink = await EventsSingleRuleSink.Create(ctx, Check, "sim2real-ortwo-");
        var source = sink.Source;
        var pattern = Dumps(new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["$or"] = new JsonArray(
                new JsonObject { ["detail-type"] = new JsonArray("Alpha") },
                new JsonObject { ["detail"] = new JsonObject { ["flag"] = new JsonArray(new JsonObject { ["exists"] = false }) } }),
            ["detail"] = new JsonObject
            {
                ["$or"] = new JsonArray(
                    new JsonObject { ["n"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray(">", 10) }) },
                    new JsonObject { ["ip"] = new JsonArray(new JsonObject { ["cidr"] = "10.0.0.0/8" }) }),
            },
        });
        var ruleArn = await EventsSingleRuleSink.PutRule(ctx, sink, Check, pattern);

        var stored = (await events.DescribeRuleAsync(new DescribeRuleRequest { Name = sink.Bus, EventBusName = sink.Bus })).EventPattern;
        Ensure(
            JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(pattern)),
            $"DescribeRule returned a different pattern: {Repr(stored)}");

        await EventsSingleRuleSink.Target(ctx, sink, ruleArn);

        var want = Cases.Where(c => c.Expected).Select(c => c.Case).ToHashSet();
        var tepHits = new HashSet<string>();
        foreach (var (@case, detailType, detail, _) in Cases)
        {
            var @event = new JsonObject
            {
                ["id"] = "9b3e1f20-5a4c-4d7e-8f6a-0c2b1d3e4f5a",
                ["detail-type"] = detailType,
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2024-03-01T12:00:00Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
                ["detail"] = CaseDetail(@case, detail),
            };
            if ((await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = Dumps(@event) })).Result == true)
            {
                tepHits.Add(@case);
            }
        }

        Ensure(tepHits.SetEquals(want), $"TestEventPattern matched {Repr(Sorted(tepHits))}, expected {Repr(Sorted(want))}");

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                .. Cases.Select(c => new PutEventsRequestEntry
                {
                    Source = source,
                    DetailType = c.DetailType,
                    EventBusName = sink.Bus,
                    Detail = Dumps(CaseDetail(c.Case, c.Detail)),
                }),
            ],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        // The matching cases are the positive control; after they arrive the queue is read for three
        // times their latency so a late delivery of a non-matching case is caught.
        var seen = await EventsSingleRuleSink.Collect(ctx, sink, want, got => $"only {Repr(got)} of the matching cases {Repr(Sorted(want))} arrived");

        var stray = Sorted(seen.Except(want));
        Ensure(stray.Count == 0, $"events failing one of the two $or arrays were delivered: {Repr(stray)}");
        Ensure(seen.SetEquals(want), $"the queue received {Repr(Sorted(seen))}, expected {Repr(Sorted(want))}");
    }
}
