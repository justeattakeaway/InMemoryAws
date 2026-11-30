// Translated from behavioral/events/check_exists_verdicts_are_complementary_across_scalar_and_array_element_types.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.exists-verdicts-are-complementary-across-scalar-and-array-element-types</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsVerdictsAreComplementaryAcrossScalarAndArrayElementTypes
{
    private const string Check = "exists-verdicts-are-complementary-across-scalar-and-array-element-types";
    private const string DetailType = "InventoryAdjusted";
    private const string Source = "sim2real.warehouse";

    // JSON text placed at detail.meta.flag (null: the leaf is left out), and whether it counts as present.
    private static readonly (string Label, string? Flag, bool Want)[] Cases =
    [
        ("leaf-missing", null, false),
        ("plain-string", "\"on\"", true),
        ("negative-float", "-2.75", true),
        ("boolean-true", "true", true),
        ("json-null", "null", true),
        ("array-of-null", "[null]", true),
        ("array-of-numbers", "[3, 4]", true),
        ("array-of-mixed-scalars", "[\"x\", 7, false]", true),
        ("plain-object", "{\"k\": 1}", false),
        ("array-of-objects", "[{\"k\": 1}]", false),
        ("nested-empty-array", "[[]]", false),
    ];

    private static readonly (string Label, string Pattern)[] Patterns =
    [
        ("present", Dumps(ExistsPattern(true))),
        ("absent", Dumps(ExistsPattern(false))),
    ];

    private static JsonObject ExistsPattern(bool exists) => new()
    {
        ["detail-type"] = new JsonArray(DetailType),
        ["detail"] = new JsonObject
        {
            ["meta"] = new JsonObject { ["flag"] = new JsonArray(new JsonObject { ["exists"] = exists }) },
        },
    };

    private static string DetailText(string label, string? flag)
    {
        var meta = flag is null ? "{\"other\": 1}" : "{\"flag\": " + flag + "}";
        return "{\"case\": \"" + label + "\", \"meta\": " + meta + "}";
    }

    private static string EventText(FidelityContext ctx, string detail)
    {
        var head = Dumps(new JsonObject
        {
            ["id"] = "0d6a3c1e-5b7f-4e2a-9c8d-7f1e2a3b4c5d",
            ["version"] = "0",
            ["detail-type"] = DetailType,
            ["source"] = Source,
            ["account"] = ctx.Account,
            ["time"] = "2025-03-04T05:06:07Z",
            ["region"] = ctx.Region,
            ["resources"] = new JsonArray(),
        });
        return head[..^1] + ", \"detail\": " + detail + "}";
    }

    /// <summary>
    /// Every event put on a bus reaches exactly one of an `exists: true` and an `exists: false` rule
    /// on the same leaf: a scalar, null or array of scalars is present, an object, an array of objects
    /// or of arrays and a missing leaf are absent, and TestEventPattern gives the same verdicts.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.exists-verdicts-are-complementary-across-scalar-and-array-element-types")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check polls until time_left() - 60 s, which is already past under the runner's 60-second emulator budget, so it gives up before its first receive")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var (bus, busArn) = await CreateBus(ctx, "sim2real-exists-bus-", Check);
        var rulesArnPrefix = RuleArnPrefix(busArn);

        var queues = new Dictionary<string, string>();
        foreach (var (label, pattern) in Patterns)
        {
            var (url, arn) = await CreateQueue(ctx, "sim2real-exists-q-", Check);
            await AllowEventBridge(ctx, url, arn, rulesArnPrefix + "*", like: true);
            await RoutedRule(ctx, bus, "sim2real-exists-rule-", pattern, Check, arn);
            queues[label] = url;
        }

        var details = Cases.ToDictionary(c => c.Label, c => DetailText(c.Label, c.Flag));
        var entries = details.Values.Select(text => new PutEventsRequestEntry { Source = Source, DetailType = DetailType, Detail = text, EventBusName = bus }).ToList();
        for (var start = 0; start < entries.Count; start += 10)
        {
            var put = await events.PutEventsAsync(new PutEventsRequest { Entries = entries.GetRange(start, Math.Min(10, entries.Count - start)) });
            Ensure(put.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(put)}");
        }

        var wanted = new Dictionary<string, HashSet<string>>
        {
            ["present"] = [.. Cases.Where(c => c.Want).Select(c => c.Label)],
            ["absent"] = [.. Cases.Where(c => !c.Want).Select(c => c.Label)],
        };
        var got = await Delivered(ctx, queues, wanted);

        var both = Sorted(got["present"].Intersect(got["absent"]));
        Ensure(both.Count == 0, $"events delivered by both the exists:true and exists:false rule: {Repr(both)}");
        Ensure(
            wanted.All(kv => got[kv.Key].SetEquals(kv.Value)),
            $"delivered per rule {Repr(got.ToDictionary(kv => kv.Key, kv => Sorted(kv.Value)))}, " +
            $"expected {Repr(wanted.ToDictionary(kv => kv.Key, kv => Sorted(kv.Value)))}");

        var disagree = new List<(string, Dictionary<string, object?>)>();
        foreach (var (label, _, want) in Cases)
        {
            var @event = EventText(ctx, details[label]);
            var verdicts = new Dictionary<string, object?>();
            foreach (var (k, p) in Patterns)
            {
                verdicts[k] = (await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = p, Event = @event })).Result;
            }

            if (!Equals(verdicts["present"], want) || !Equals(verdicts["absent"], !want))
            {
                disagree.Add((label, verdicts));
            }
        }

        Ensure(disagree.Count == 0, $"TestEventPattern differs from what the rules delivered: {Repr(disagree)}");
    }

    private static async Task<HashSet<string>> Receive(FidelityContext ctx, string url, int waitSeconds) =>
        (await ReceiveBodies(ctx, url, waitSeconds)).Select(b => DetailString(b, "case")!).ToHashSet();

    /// <summary>Case labels each queue receives: polled until every wanted one arrived, then drained twice more.</summary>
    private static async Task<Dictionary<string, HashSet<string>>> Delivered(
        FidelityContext ctx, Dictionary<string, string> queues, Dictionary<string, HashSet<string>> wanted)
    {
        var deadline = TimeSpan.FromSeconds(Math.Min(240.0, ctx.TimeLeftSeconds - 60.0));
        var started = FidelityTime.StartNew();
        var got = queues.Keys.ToDictionary(k => k, _ => new HashSet<string>());
        while (!queues.Keys.All(k => wanted[k].IsSubsetOf(got[k])))
        {
            if (started.Elapsed > deadline)
            {
                var missing = queues.Keys.ToDictionary(k => k, k => Sorted(wanted[k].Except(got[k])));
                throw Fail($"matching events never reached their rule's queue: {Repr(missing)}");
            }

            foreach (var (k, url) in queues)
            {
                got[k].UnionWith(await Receive(ctx, url, 1));
            }
        }

        // Each non-match rode in the same PutEvents burst as the matches its rule already delivered;
        // these last long polls only catch a straggler from that burst.
        for (var i = 0; i < 2; i++)
        {
            foreach (var (k, url) in queues)
            {
                got[k].UnionWith(await Receive(ctx, url, 2));
            }
        }

        return got;
    }
}
