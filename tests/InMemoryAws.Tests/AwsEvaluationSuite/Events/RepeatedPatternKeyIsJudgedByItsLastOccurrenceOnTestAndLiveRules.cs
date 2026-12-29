// Translated from behavioral/events/check_repeated_pattern_key_is_judged_by_its_last_occurrence_on_test_and_live_rules.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.repeated-pattern-key-is-judged-by-its-last-occurrence-on-test-and-live-rules</summary>
[Category("AwsEvaluationSuite")]
public sealed class RepeatedPatternKeyIsJudgedByItsLastOccurrenceOnTestAndLiveRules
{
    private const string Check = "repeated-pattern-key-is-judged-by-its-last-occurrence-on-test-and-live-rules";
    private const string PrefixLeaf = """[{"prefix": "us-"}]""";
    private const string ExcludeLeaf = """[{"anything-but": "us-east"}]""";
    private const string Primer = "us-west-2";

    // detail.location of each graded event -> (verdict when the prefix comes last,
    //                                           verdict when the exclusion comes last)
    private static readonly (string Location, bool[] Verdicts)[] Locations =
    [
        ("us-east", [true, false]),
        ("us-west-2", [true, true]),
        ("eu-west-1", [false, true]),
        ("US-west-2", [false, true]),
    ];

    /// <summary>
    /// A pattern naming one key twice is judged by the occurrence written last alone, so the two
    /// orders of the same pair select different events, on TestEventPattern and on a live rule.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.repeated-pattern-key-is-judged-by-its-last-occurrence-on-test-and-live-rules")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var source = FidelityContext.UniqueName("sim2real.dupkey.");
        (string Label, string Text)[] patterns =
        [
            ("prefix-last", PatternText(source, ExcludeLeaf, PrefixLeaf)),
            ("exclude-last", PatternText(source, PrefixLeaf, ExcludeLeaf)),
        ];

        var wrong = new List<(string, string, bool)>();
        foreach (var (location, verdicts) in Locations)
        {
            var envelope = Dumps(new JsonObject
            {
                ["version"] = "0",
                ["id"] = "0d7c5a3e-9b21-4f6a-8e44-2c1b7f9a6d30",
                ["detail-type"] = "site-report",
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2025-03-14T09:26:53Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
                ["detail"] = new JsonObject { ["mark"] = "probe", ["location"] = location },
            });
            foreach (var ((label, text), want) in patterns.Zip(verdicts))
            {
                var got = await EventsEveryEventControl.Matches(ctx, text, envelope);
                if (got != want)
                {
                    wrong.Add((label, location, got));
                }
            }
        }

        Ensure(wrong.Count == 0, $"(pattern, location, verdict) that ignore the last occurrence: {Repr(wrong)}");

        var (bus, _) = await NewBus(ctx, "sim2real-dupkey-bus-", Check);
        var queues = new Dictionary<string, string>();
        foreach (var (label, text) in patterns.Append(("every", EventsEveryEventControl.SourceOnly(source))))
        {
            var queue = await NewQueue(ctx, $"sim2real-dupkey-{label}-", Check, goneCodes: QueueGoneCodes);
            var (rule, ruleArn) = await NewRule(ctx, bus, $"sim2real-dupkey-{label}-", text, Check);
            await Point(ctx, bus, rule, ruleArn, queue, "q", "PutTargets failed");
            queues[label] = queue.Url;
        }

        async Task DrainInto(Dictionary<string, HashSet<string>> into)
        {
            foreach (var (label, url) in queues)
            {
                into[label].UnionWith((await Pull(ctx, url, 2)).Select(e => DetailText(e, "mark")));
            }
        }

        // A new rule can miss the first events after its creation: prime until every rule delivers.
        var primed = queues.Keys.ToDictionary(label => label, _ => new HashSet<string>());
        bool AllPrimed() => primed.Values.All(marks => marks.Count > 0);
        for (var attempt = 0; attempt < 6 && !AllPrimed(); attempt++)
        {
            await Send(ctx, bus, source, [($"primer-{attempt}", Primer)]);
            for (var i = 0; i < 4 && !AllPrimed(); i++)
            {
                await DrainInto(primed);
            }
        }

        Ensure(AllPrimed(), $"rules that never delivered a primer event: {Repr(primed)}");

        var marks = Locations.ToDictionary(l => FidelityContext.UniqueName($"{l.Location}-"), l => l.Location);
        await Send(ctx, bus, source, [.. marks.Select(kv => (kv.Key, kv.Value))]);
        var seen = queues.Keys.ToDictionary(label => label, _ => new HashSet<string>());
        var began = FidelityTime.StartNew();
        while (!marks.Keys.All(seen["every"].Contains))
        {
            Ensure(
                began.Elapsed.TotalSeconds < 120,
                $"the source-only rule delivered {Repr(Sorted(seen["every"]))} of {Repr(Sorted(marks.Keys))}");
            await DrainInto(seen);
        }

        // Keep reading for three times the control's delivery time, so a late wrong match shows.
        var holdFor = Math.Max(10.0, 3.0 * began.Elapsed.TotalSeconds);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < holdFor)
        {
            await DrainInto(seen);
        }

        for (var index = 0; index < patterns.Length; index++)
        {
            var label = patterns[index].Label;
            var want = Sorted(Locations.Where(l => l.Verdicts[index]).Select(l => l.Location));
            var got = Sorted(seen[label].Where(marks.ContainsKey).Select(m => marks[m]));
            Ensure(got.SequenceEqual(want), $"the {label} rule delivered {Repr(got)}, expected {Repr(want)}");
        }
    }

    /// <summary>Pattern JSON whose detail object names <c>location</c> twice, <paramref name="first"/> then <paramref name="last"/>.</summary>
    private static string PatternText(string source, string first, string last) =>
        "{\"source\": [" + Dumps(JsonValue.Create(source)) + "], \"detail\": {\"location\": " + first + ", \"location\": " + last + "}}";

    private static async Task Send(FidelityContext ctx, string bus, string source, (string Mark, string Location)[] marks)
    {
        var answer = await Put(ctx, [.. marks.Select(m => new PutEventsRequestEntry
        {
            EventBusName = bus,
            Source = source,
            DetailType = "site-report",
            Detail = Dumps(new JsonObject { ["mark"] = m.Mark, ["location"] = m.Location }),
        })]);
        Ensure(answer.FailedEntryCount == 0, $"PutEvents failed: {EventsFidelity.EntriesRepr(answer)}");
    }
}
