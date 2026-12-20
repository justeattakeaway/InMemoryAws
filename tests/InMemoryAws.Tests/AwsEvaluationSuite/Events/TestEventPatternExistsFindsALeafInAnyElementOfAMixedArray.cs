// Translated from behavioral/events/check_test_event_pattern_exists_finds_a_leaf_in_any_element_of_a_mixed_array.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-exists-finds-a-leaf-in-any-element-of-a-mixed-array</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternExistsFindsALeafInAnyElementOfAMixedArray
{
    // (label, value of detail.tag, whether a leaf sits at detail.tag)
    private static readonly (string Label, string Tag, bool Leaf)[] Values =
    [
        ("null-only", "[null]", true),
        ("boolean-only", "[true]", true),
        ("empty-object-then-string", """[{}, "blue"]""", true),
        ("object-then-number", """[{"shade": 2}, 3]""", true),
        ("empty-array-then-string", """[[], "blue"]""", true),
        ("null-then-empty-object", "[null, {}]", true),
        ("array-holding-a-number", "[[7]]", true),
        ("empty-object-only", "[{}]", false),
        ("object-only", """[{"shade": "dark"}]""", false),
        ("empty-array-only", "[[]]", false),
    ];

    /// <summary>
    /// `exists: true` on an array is the disjunction of its verdicts on each element sent alone,
    /// so one scalar or null beside objects or arrays satisfies it; `exists: false` is its complement.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-exists-finds-a-leaf-in-any-element-of-a-mixed-array")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var present = """{"detail": {"tag": [{"exists": true}]}}""";
        var absent = """{"detail": {"tag": [{"exists": false}]}}""";

        async Task<bool?> Verdict(string pattern, JsonNode? tag) =>
            (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = Envelope(ctx, tag) })).Result;

        var alone = new Dictionary<string, bool?>();
        var (notDisjunction, notComplement, wrong) = (new List<object?>(), new List<object?>(), new List<object?>());
        foreach (var (label, tagJson, leaf) in Values)
        {
            var tag = JsonNode.Parse(tagJson)!.AsArray();
            var singles = new List<bool?>();
            foreach (var element in tag)
            {
                var key = Dumps(element);
                if (!alone.ContainsKey(key))
                {
                    alone[key] = await Verdict(present, element);
                }

                singles.Add(alone[key]);
            }

            var yes = await Verdict(present, tag);
            var no = await Verdict(absent, tag);
            if (yes != singles.Any(s => s == true))
            {
                notDisjunction.Add((label, yes, singles));
            }

            if (no == yes)
            {
                notComplement.Add((label, yes, no));
            }

            if (yes != leaf)
            {
                wrong.Add((label, yes, leaf));
            }
        }

        Ensure(
            notDisjunction.Count == 0,
            "(label, array verdict, per-element verdicts) where exists:true on the array is not the " +
            $"disjunction over its elements: {Repr(notDisjunction)}");
        Ensure(notComplement.Count == 0, $"(label, exists:true, exists:false) pairs that are not complementary: {Repr(notComplement)}");
        Ensure(wrong.Count == 0, $"(label, exists:true, expected) verdicts that are wrong: {Repr(wrong)}");
    }

    private static string Envelope(FidelityContext ctx, JsonNode? tag) => Dumps(new JsonObject
    {
        ["id"] = "6e1f0b2a-93c4-4d58-a7e2-1b0c9d8f4a63",
        ["version"] = "0",
        ["detail-type"] = "Item Labelled",
        ["source"] = "example.catalog",
        ["account"] = ctx.Account,
        ["time"] = "2024-03-09T12:00:00Z",
        ["region"] = ctx.Region,
        ["resources"] = new JsonArray(),
        ["detail"] = new JsonObject { ["tag"] = tag?.DeepClone() },
    });
}
