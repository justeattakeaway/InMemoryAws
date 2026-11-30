using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.2's <c>events/check_*_rule_*</c> pattern checks share (anything-but list,
/// equals-ignore-case, exists, numeric band, suffix; each Python file carries its own copy): every
/// case is first judged by TestEventPattern, then put on a bus with two rules aimed at one queue, the
/// pattern under test ("filtered") and a source-only catch-all ("control"), each target labelling
/// what it delivers with its route and the event's marker through an InputTransformer. The control
/// route seeing every marker is the barrier for the filtered route's absences.
/// </summary>
public static class EventsLabelledRoutes
{
    /// <summary>One case: its label, the detail JSON text TestEventPattern judges, and whether the pattern matches it.</summary>
    public sealed record Case(string Label, string Detail, bool Want);

    /// <summary>What a check varies; <c>{slug}</c> names its resources (<c>sim2real-{slug}-bus-</c>, <c>sim2real-{slug}-probe</c>).</summary>
    public sealed record Spec(
        string Check,
        string Slug,
        Func<string, JsonObject> Pattern,
        IReadOnlyList<Case> Cases,
        Func<Case, string, string> DetailWithMarker,
        Func<Case, string> DescribeForTestEventPattern,
        string RouteNoun,
        Func<List<string>, List<string>, string> FilteredMismatch);

    /// <summary>The dict cases' <c>json.dumps({**detail, "marker": marker})</c>.</summary>
    public static string MarkedDetail(Case @case, string marker)
    {
        ArgumentNullException.ThrowIfNull(@case);
        var detail = Parse(@case.Detail);
        detail["marker"] = marker;
        return Dumps(detail);
    }

    /// <summary>The dict cases' <c>({detail!r})</c>.</summary>
    public static string DescribeDetail(Case @case)
    {
        ArgumentNullException.ThrowIfNull(@case);
        return $"({Repr(Parse(@case.Detail))})";
    }

    /// <summary>Runs the check the <paramref name="spec"/> describes.</summary>
    public static async Task Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var detailType = $"sim2real-{spec.Slug}-probe";
        var source = FidelityContext.UniqueName($"sim2real.{spec.Slug}.");
        var pattern = spec.Pattern(source);

        foreach (var @case in spec.Cases)
        {
            var got = (await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = Envelope(ctx, source, detailType, @case.Detail),
            })).Result;
            Ensure(
                got == @case.Want,
                $"TestEventPattern for {Repr(@case.Label)} {spec.DescribeForTestEventPattern(@case)}: expected {Repr(@case.Want)}, got {Repr(got)}");
        }

        var (bus, _) = await CreateBus(ctx, $"sim2real-{spec.Slug}-bus-", spec.Check);
        var (url, queueArn) = await CreateQueue(ctx, $"sim2real-{spec.Slug}-q-", spec.Check);

        // The source-only twin sees every entry, so a withheld marker is the pattern's verdict.
        var filteredArn = await RoutedRule(ctx, spec, bus, pattern, queueArn, "filtered");
        var controlArn = await RoutedRule(ctx, spec, bus, new JsonObject { ["source"] = new JsonArray(source) }, queueArn, "control");
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new()
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = queueArn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = new JsonArray(filteredArn, controlArn) } },
                    }),
                }),
            },
        });

        var markers = spec.Cases.ToDictionary(c => c.Label, c => FidelityContext.UniqueName($"{c.Label}-"));
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                .. spec.Cases.Select(c => new PutEventsRequestEntry
                {
                    EventBusName = bus,
                    Source = source,
                    DetailType = detailType,
                    Detail = spec.DetailWithMarker(c, markers[c.Label]),
                }),
            ],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused an entry: {EntriesRepr(sent)}");

        var everything = markers.Values.ToHashSet();
        var expected = spec.Cases.Where(c => c.Want).Select(c => markers[c.Label]).ToHashSet();
        var control = new HashSet<string>();
        var filtered = new HashSet<string>();
        async Task Absorb()
        {
            foreach (var (route, marker) in await Receive(ctx, url))
            {
                (route == "control" ? control : filtered).Add(marker);
            }
        }

        var start = FidelityTime.StartNew();
        while (!(everything.IsSubsetOf(control) && expected.IsSubsetOf(filtered)))
        {
            Ensure(
                start.Elapsed < TimeSpan.FromSeconds(120),
                $"within 120 s the catch-all route delivered {Repr(Sorted(control))} of {Repr(Sorted(everything))} " +
                $"and the {spec.RouteNoun} route {Repr(Sorted(filtered))} of {Repr(Sorted(expected))}");
            await Absorb();
        }

        // Keep reading until three times the delivery latency has passed, so a late wrong one is caught.
        var holdFor = TimeSpan.FromSeconds(Math.Max(10.0, 2.0 * start.Elapsed.TotalSeconds));
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < holdFor)
        {
            await Absorb();
        }

        // The queue itself must hold nothing either: no withheld event waits visible or in flight.
        var countsStarted = FidelityTime.StartNew();
        Dictionary<string, string> counts;
        while (true)
        {
            counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            if (counts.Values.All(v => v == "0") || countsStarted.Elapsed > TimeSpan.FromSeconds(60))
            {
                break;
            }

            await Absorb();
        }

        Ensure(
            counts.Count == 2 && counts.GetValueOrDefault("ApproximateNumberOfMessages") == "0" && counts.GetValueOrDefault("ApproximateNumberOfMessagesNotVisible") == "0",
            $"after every delivery was read the queue still reports {Repr(counts)}");
        Ensure(filtered.SetEquals(expected), spec.FilteredMismatch(Sorted(filtered), Sorted(expected)));
        Ensure(control.SetEquals(everything), $"the catch-all route delivered {Repr(Sorted(control))}, expected {Repr(Sorted(everything))}");
    }

    /// <summary>A full event envelope as TestEventPattern requires it, around raw detail JSON.</summary>
    private static string Envelope(FidelityContext ctx, string source, string detailType, string detail)
    {
        var head = Dumps(new JsonObject
        {
            ["version"] = "0",
            ["id"] = "6a7e8feb-b491-4cf7-a9f1-bf3703467718",
            ["detail-type"] = detailType,
            ["source"] = source,
            ["account"] = ctx.Account,
            ["time"] = "2025-03-04T05:06:07Z",
            ["region"] = ctx.Region,
            ["resources"] = new JsonArray(),
        });
        return head[..^1] + ", \"detail\": " + detail + "}";
    }

    /// <summary>A rule on <paramref name="bus"/> whose target labels each delivery with <paramref name="route"/> and the event's marker.</summary>
    private static async Task<string> RoutedRule(FidelityContext ctx, Spec spec, string bus, JsonObject pattern, string queueArn, string route)
    {
        var events = ctx.Events;
        var name = FidelityContext.UniqueName($"sim2real-{spec.Slug}-{route}-");
        var arn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = name,
            EventBusName = bus,
            EventPattern = Dumps(pattern),
            State = RuleState.ENABLED,
            Tags = Tags(spec.Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = name,
            EventBusName = bus,
            Targets =
            [
                new Target
                {
                    Id = "labelled-queue",
                    Arn = queueArn,
                    InputTransformer = new InputTransformer
                    {
                        InputPathsMap = new() { ["m"] = "$.detail.marker" },
                        InputTemplate = "{\"route\": \"" + route + "\", \"marker\": <m>}",
                    },
                },
            ],
        });
        Ensure((put.FailedEntryCount ?? 0) == 0, $"PutTargets refused the queue target: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = ["labelled-queue"] }), NotFound));
        return arn;
    }

    /// <summary>One long poll; returns (route, marker) pairs and deletes what it read.</summary>
    private static async Task<List<(string Route, string Marker)>> Receive(FidelityContext ctx, string url) =>
        [.. (await ReceiveBodies(ctx, url, 2, delete: true)).Select(b => (b!["route"]!.GetValue<string>(), b["marker"]!.GetValue<string>()))];
}
