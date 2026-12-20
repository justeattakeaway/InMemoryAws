// Translated from behavioral/sns/check_filter_policy_wildcard_pattern_with_four_wildcards_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.filter-policy-wildcard-pattern-with-four-wildcards-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FilterPolicyWildcardPatternWithFourWildcardsRejected
{
    private const string Check = "filter-policy-wildcard-pattern-with-four-wildcards-rejected";

    private static readonly JsonNode Three = JsonNode.Parse("""{"file": [{"wildcard": "img-*-v*.p*"}]}""")!;

    private static readonly JsonNode Four = JsonNode.Parse("""{"file": [{"wildcard": "img-*-v*.p*g*"}]}""")!;

    private static readonly string[] Matching = ["img-cat-v2.png", "img-a-b-v10.pdf"];

    private static readonly string[] Missing = ["doc-cat-v2.png", "img-cat-x2.png"];

    private static readonly JsonNode Twin = new JsonObject { ["file"] = new JsonArray(Missing.Select(m => (JsonNode?)m).ToArray()) };

    /// <summary>
    /// A wildcard pattern holds at most three wildcards: four are refused and the stored three-wildcard
    /// policy stays, still delivering exactly the attribute values its glob spans while an exact-match
    /// twin on the same topic receives the values it withholds.
    /// </summary>
    [Test]
    [DisplayName("sns.filter-policy-wildcard-pattern-with-four-wildcards-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topic = await CreateTopic(ctx, "sim2real-behav-snswc4-", Check);

        var (globUrl, sub) = await SubscribedQueue(ctx, topic, Three);
        // The twin's exact-match filter admits only the values the glob withholds.
        var (twinUrl, _) = await SubscribedQueue(ctx, topic, Twin);

        var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = PyDumps(Four),
        }));
        (string?, string?) expected = ("InvalidParameter",
            "Invalid parameter: Wildcard complexity too high: pattern exceeds maximum allowed wildcards");
        Ensure(got == expected, $"a four-wildcard pattern: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var stored = await StoredFilterPolicy(ctx, sub);
        Ensure(JsonNode.DeepEquals(stored, Three), $"the refused update replaced the stored policy; it reads {ReprJson(stored)}");

        foreach (var body in Missing.Concat(Matching))
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic, Message = body, MessageAttributes = new() { ["file"] = StringAttribute(body) },
            });
        }

        var seen = new Dictionary<string, HashSet<string>> { ["glob"] = [], ["twin"] = [] };
        var want = new Dictionary<string, HashSet<string>> { ["glob"] = [.. Matching], ["twin"] = [.. Missing] };
        var queues = new Dictionary<string, string> { ["glob"] = globUrl, ["twin"] = twinUrl };
        var start = FidelityTime.StartNew();
        while (want.Any(w => !w.Value.IsSubsetOf(seen[w.Key])))
        {
            Ensure(start.Elapsed < TimeSpan.FromSeconds(90), $"expected deliveries {ReprSets(want)} never all arrived; saw {ReprSets(seen)}");
            foreach (var k in queues.Keys)
            {
                seen[k].UnionWith(await Drain(ctx, queues[k]));
            }
        }

        // The twin already holds every withheld value; a stray copy on the glob queue is still held off
        // for three times the measured delivery latency.
        var holdWatch = FidelityTime.StartNew();
        var hold = TimeSpan.FromSeconds(Math.Max(10.0, 3 * start.Elapsed.TotalSeconds));
        while (holdWatch.Elapsed < hold)
        {
            foreach (var k in queues.Keys)
            {
                seen[k].UnionWith(await Drain(ctx, queues[k]));
            }
        }

        Ensure(want.All(w => w.Value.SetEquals(seen[w.Key])),
            $"the three-wildcard glob and its exact-match twin must split the values as {ReprSets(want)}, got {ReprSets(seen)}");
    }

    /// <summary>Bodies of whatever one long poll (2 s, every attribute) returns, each deleted once read.</summary>
    private static async Task<List<string>> Drain(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2, messageAttributeNames: ["All"])).Select(m => m.Body).ToList();

    /// <summary>A tagged queue only <paramref name="topic"/> may send to, subscribed raw under <paramref name="policy"/>: (url, subscription).</summary>
    private static async Task<(string Url, string Sub)> SubscribedQueue(FidelityContext ctx, string topic, JsonNode policy)
    {
        var (url, arn) = await CreateQueue(ctx, "sim2real-behav-snswc4-", Check, topic);
        var sub = await Subscribe(ctx, topic, arn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = PyDumps(policy) });
        var stored = await StoredFilterPolicy(ctx, sub);
        Ensure(JsonNode.DeepEquals(stored, policy), $"the policy {ReprJson(policy)} read back as {ReprJson(stored)}");
        return (url, sub);
    }
}
