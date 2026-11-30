// Translated from behavioral/events/check_wildcard_on_detail_type_and_resources_delivers_only_events_the_glob_spans.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.wildcard-on-detail-type-and-resources-delivers-only-events-the-glob-spans</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardOnDetailTypeAndResourcesDeliversOnlyEventsTheGlobSpans
{
    private const string Check = "wildcard-on-detail-type-and-resources-delivers-only-events-the-glob-spans";
    private const string GoodArn = "arn:aws:s3:::sim2real-wc/inbox/report.csv";

    // case -> (detail-type, resources, expected verdict). The glob is anchored at both ends, a star
    // spans any run (empty and "/" included), matching is case-sensitive and an array field matches
    // when any element does.
    private static readonly (string Case, string DetailType, List<string> Resources, bool Hit)[] Cases =
    [
        ("plain", "Order 42 placed", [GoodArn], true),
        ("empty-run", "Order  placed", [GoodArn], true),
        ("any-element", "Order 7 placed", ["arn:aws:sqs:::other", "arn:aws:s3:::sim2real-wc2/inbox/a/b.csv"], true),
        ("trailing-text", "Order 42 placed late", [GoodArn], false),
        ("leading-text", "Big Order 42 placed", [GoodArn], false),
        ("case-differs", "order 42 placed", [GoodArn], false),
        ("resource-suffix", "Order 42 placed", [GoodArn + ".gz"], false),
        ("resource-prefix", "Order 42 placed", ["copy-of-" + GoodArn], false),
        ("no-resources", "Order 42 placed", [], false),
    ];

    /// <summary>
    /// A wildcard on the envelope's detail-type and resources delivers exactly the events its
    /// anchored, case-sensitive glob spans, and TestEventPattern gives the same verdict for each.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.wildcard-on-detail-type-and-resources-delivers-only-events-the-glob-spans")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sink = await EventsSingleRuleSink.Create(ctx, Check, "sim2real-wcenv-");
        var source = sink.Source;
        var pattern = Dumps(new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail-type"] = new JsonArray(new JsonObject { ["wildcard"] = "Order * placed" }),
            ["resources"] = new JsonArray(new JsonObject { ["wildcard"] = "arn:aws:s3:::sim2real-*/inbox/*.csv" }),
        });
        var ruleArn = await EventsSingleRuleSink.PutRule(ctx, sink, Check, pattern);
        await EventsSingleRuleSink.Target(ctx, sink, ruleArn);

        var want = Cases.Where(c => c.Hit).Select(c => c.Case).ToHashSet();
        var tepHits = new HashSet<string>();
        foreach (var (@case, detailType, resources, _) in Cases)
        {
            var @event = new JsonObject
            {
                ["id"] = "6a7e8feb-b491-4cf7-a9f1-bf3703467718",
                ["detail-type"] = detailType,
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2024-03-01T12:00:00Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray([.. resources.Select(r => (JsonNode)r)]),
                ["detail"] = new JsonObject { ["case"] = @case },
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
                    Resources = c.Resources,
                    EventBusName = sink.Bus,
                    Detail = Dumps(new JsonObject { ["case"] = c.Case }),
                }),
            ],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        // Wait for every matching event, then keep reading for three times that latency so a
        // late non-matching delivery is caught.
        var seen = await EventsSingleRuleSink.Collect(ctx, sink, want, got => $"only {Repr(got)} of the matching cases {Repr(Sorted(want))} arrived");
        Ensure(seen.SetEquals(want), $"the queue received {Repr(Sorted(seen))}; the glob spans only {Repr(Sorted(want))}");
    }
}
