// Translated from behavioral/events/check_put_events_resources_are_delivered_verbatim_and_an_empty_string_resource_routes_its_own_rule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-resources-are-delivered-verbatim-and-an-empty-string-resource-routes-its-own-rule</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsResourcesAreDeliveredVerbatimAndAnEmptyStringResourceRoutesItsOwnRule
{
    private const string TagValue = "put-events-resources";

    private static readonly (string Tag, List<string> Resources)[] Plan =
    [
        ("not-arn", ["order-7", "sim2real:not:an:arn"]),
        ("blank", [""]),
        ("repeated", ["same", "other", "same"]),
        ("many", [.. Enumerable.Range(0, 60).Select(i => $"item-{i.ToString("000", CultureInfo.InvariantCulture)}")]),
        ("none", []),
    ];

    /// <summary>
    /// Resources is free-form: values that are not ARNs, the empty string, repeats and long lists
    /// arrive in the envelope exactly as sent, and a rule on an empty-string resource routes only the
    /// event that lists one, not the event with no resources.
    /// </summary>
    [Test]
    [DisplayName("events.put-events-resources-are-delivered-verbatim-and-an-empty-string-resource-routes-its-own-rule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var source = FidelityContext.UniqueName("sim2real.evres.");
        var (bus, _) = await NewBus(ctx, "sim2real-evres-", TagValue);
        var allUrl = await RoutedQueue(ctx, bus, new JsonObject { ["source"] = new JsonArray(source) });
        var blankUrl = await RoutedQueue(ctx, bus, new JsonObject { ["source"] = new JsonArray(source), ["resources"] = new JsonArray("") });

        PutEventsRequestEntry Entry(string detailType, List<string> resources, string tag) => new()
        {
            EventBusName = bus, Source = source, DetailType = detailType, Resources = resources, Detail = Dumps(new JsonObject { ["tag"] = tag }),
        };

        // New rules may not route at once: resend until each rule has delivered a readiness entry.
        var latency = 0.0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var sentAt = FidelityTime.StartNew();
            var ready = await Put(ctx, Entry("readiness", [""], "ready"));
            Ensure(ready.FailedEntryCount == 0, $"the readiness entry failed: {EventsFidelity.EntriesRepr(ready)}");
            var (seenAll, seenBlank) = (false, false);
            while (sentAt.Elapsed.TotalSeconds < 15 && !(seenAll && seenBlank))
            {
                seenAll |= (await Pull(ctx, allUrl, 1)).Any(e => (string?)e["detail-type"] == "readiness");
                seenBlank |= (await Pull(ctx, blankUrl, 1)).Any(e => (string?)e["detail-type"] == "readiness");
            }

            if (seenAll && seenBlank)
            {
                latency = sentAt.Elapsed.TotalSeconds;
                break;
            }

            Ensure(
                attempt < 7,
                $"readiness not delivered in 8 attempts: source rule {Repr(seenAll)}, empty-resource rule {Repr(seenBlank)}");
        }

        var started = FidelityTime.StartNew();
        var resp = await Put(ctx, [.. Plan.Select(p => Entry("graded", p.Resources, p.Tag))]);
        Ensure(resp.FailedEntryCount == 0, $"an entry failed: {EventsFidelity.EntriesRepr(resp)}");
        var ids = new Dictionary<string, string>();
        foreach (var ((tag, _), result) in Plan.Zip(resp.Entries))
        {
            ids[result.EventId] = tag;
        }

        Ensure(ids.Count == Plan.Length, $"EventIds are not distinct: {EventsFidelity.EntriesRepr(resp)}");

        var everything = new Dictionary<string, JsonObject>();
        var blankOnly = new Dictionary<string, JsonObject>();

        async Task Collect()
        {
            foreach (var (url, store) in new[] { (allUrl, everything), (blankUrl, blankOnly) })
            {
                foreach (var env in await Pull(ctx, url, 1))
                {
                    if (ids.TryGetValue(env["id"]!.GetValue<string>(), out var tag))
                    {
                        store[tag] = env;
                    }
                }
            }
        }

        while (!(everything.Count == Plan.Length && blankOnly.ContainsKey("blank")))
        {
            Ensure(
                started.Elapsed.TotalSeconds < 120,
                $"within 120 s the source rule delivered {Repr(Sorted(everything.Keys))} and the " +
                $"empty-resource rule {Repr(Sorted(blankOnly.Keys))}");
            await Collect();
        }

        var gradedLatency = started.Elapsed.TotalSeconds;

        foreach (var (tag, resources) in Plan)
        {
            var got = everything[tag]["resources"];
            Ensure(SameStrings(got, resources), $"entry {tag} sent Resources {Repr(resources)} and arrived with {Repr(got)}");
        }

        Ensure(
            SameStrings(blankOnly["blank"]["resources"], [""]),
            $"the empty-resource rule delivered resources {Repr(blankOnly["blank"]["resources"])}");

        // Only the entry listing an empty string may reach the empty-resource rule.
        var windowLength = Math.Max(10.0, Math.Max(3 * latency, 3 * gradedLatency));
        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < windowLength)
        {
            await Collect();
        }

        Ensure(
            Sorted(blankOnly.Keys).SequenceEqual(["blank"]),
            $"the empty-resource rule delivered {Repr(Sorted(blankOnly.Keys))}, expected only the blank entry");
    }

    private static bool SameStrings(JsonNode? got, List<string> want) =>
        got is JsonArray array && JsonNode.DeepEquals(array, new JsonArray([.. want.Select(w => (JsonNode)w)]));

    /// <summary>A queue that a new rule on <paramref name="bus"/> with <paramref name="pattern"/> delivers to; returns its URL.</summary>
    private static async Task<string> RoutedQueue(FidelityContext ctx, string bus, JsonObject pattern)
    {
        var queue = await NewQueue(ctx, "sim2real-evres-", TagValue);
        var (rule, ruleArn) = await NewRule(ctx, bus, "sim2real-evres-", Dumps(pattern), TagValue);
        await Point(ctx, bus, rule, ruleArn, queue, "inbox", "PutTargets failed");
        return queue.Url;
    }
}
