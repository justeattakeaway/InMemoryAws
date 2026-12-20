// Translated from behavioral/sns/check_wildcard_filter_is_anchored_spans_empty_runs_and_its_anything_but_twin_gets_the_rest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.wildcard-filter-is-anchored-spans-empty-runs-and-its-anything-but-twin-gets-the-rest</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardFilterIsAnchoredSpansEmptyRunsAndItsAnythingButTwinGetsTheRest
{
    private const string Check = "wildcard-filter-is-anchored-spans-empty-runs-and-its-anything-but-twin-gets-the-rest";

    private const string Glob = "log*.txt";

    private static readonly string[] Spanned = ["log.txt", "logs/2024/app.txt"];

    private static readonly string[] Outside = ["log.txt.bak", "oldlog.txt", "LOG1.txt"];

    /// <summary>
    /// A wildcard filter is anchored at both ends, case-sensitive, and its star spans an empty run or
    /// slashes; its anything-but twin on the same topic receives exactly the values the glob withholds.
    /// </summary>
    [Test]
    [DisplayName("sns.wildcard-filter-is-anchored-spans-empty-runs-and-its-anything-but-twin-gets-the-rest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topic = await CreateTopic(ctx, "sim2real-behav-snsglob-", Check);

        (string Label, JsonNode Policy)[] policies =
        [
            ("glob", new JsonObject { ["file"] = new JsonArray(new JsonObject { ["wildcard"] = Glob }) }),
            ("rest", new JsonObject { ["file"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonObject { ["wildcard"] = Glob } }) }),
        ];
        var urls = new Dictionary<string, string>();
        foreach (var (label, policy) in policies)
        {
            var (url, arn) = await CreateQueue(ctx, "sim2real-behav-snsglob-", Check, topic);
            var sub = await Subscribe(ctx, topic, arn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = PyDumps(policy) });
            var stored = await StoredFilterPolicy(ctx, sub);
            Ensure(JsonNode.DeepEquals(stored, policy), $"the {label} policy read back as {ReprJson(stored)}, not {ReprJson(policy)}");
            urls[label] = url;
        }

        foreach (var value in Spanned.Concat(Outside))
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic, Message = value, MessageAttributes = new() { ["file"] = StringAttribute(value) },
            });
        }

        var want = new Dictionary<string, HashSet<string>> { ["glob"] = [.. Spanned], ["rest"] = [.. Outside] };
        var seen = new Dictionary<string, List<string>> { ["glob"] = [], ["rest"] = [] };
        var start = FidelityTime.StartNew();
        while (want.Any(w => !w.Value.IsSubsetOf(seen[w.Key])))
        {
            Ensure(start.Elapsed < TimeSpan.FromSeconds(90), $"expected deliveries {ReprSets(want)} never all arrived; saw {Py.Repr(seen)}");
            foreach (var k in seen.Keys)
            {
                seen[k].AddRange(await Drain(ctx, urls[k]));
            }
        }

        // Each queue's stray copy is held off for three times the deliveries' own latency.
        var holdWatch = FidelityTime.StartNew();
        var hold = TimeSpan.FromSeconds(Math.Max(10.0, 3 * start.Elapsed.TotalSeconds));
        while (holdWatch.Elapsed < hold)
        {
            foreach (var k in seen.Keys)
            {
                seen[k].AddRange(await Drain(ctx, urls[k]));
            }
        }

        var got = seen.ToDictionary(kv => kv.Key, kv => kv.Value.ToHashSet());
        Ensure(want.All(w => w.Value.SetEquals(got[w.Key])),
            $"the glob and its anything-but twin must split the values as {ReprSets(want)}, got {ReprSets(got)}");
    }

    /// <summary>Bodies of whatever one long poll (1 s) returns, each deleted once read.</summary>
    private static async Task<List<string>> Drain(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(m => m.Body).ToList();
}
