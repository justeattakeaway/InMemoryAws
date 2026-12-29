// Translated from behavioral/sns/check_message_body_filter_matches_a_property_only_by_its_json_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.message-body-filter-matches-a-property-only-by-its-json-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyFilterMatchesAPropertyOnlyByItsJsonType
{
    private const string Check = "message-body-filter-matches-a-property-only-by-its-json-type";

    /// <summary>
    /// With a MessageBody scope, a numeric policy matches only a JSON number and a quoted string
    /// policy only a JSON string: 5 and "5" each reach exactly the subscription of their own type.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/numeric-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns.message-body-filter-matches-a-property-only-by-its-json-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-bodytype-"), Check);
        var numUrl = await FilteredQueue(ctx, topicArn, "num", """{"qty": [{"numeric": ["=", 5]}]}""");
        var strUrl = await FilteredQueue(ctx, topicArn, "str", """{"qty": ["5"]}""");

        async Task Publish(string ident, string qty) => await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = $$"""{"qty": {{qty}}, "id": "{{ident}}"}""",
        });

        // Warm both subscriptions: a body each policy admits, until one copy reaches each queue.
        var seenNum = new HashSet<string>();
        var seenStr = new HashSet<string>();
        bool WarmNum() => seenNum.Any(i => i.StartsWith("warm-num-", StringComparison.Ordinal));
        bool WarmStr() => seenStr.Any(i => i.StartsWith("warm-str-", StringComparison.Ordinal));
        for (var attempt = 0; attempt < 10 && !(WarmNum() && WarmStr()); attempt++)
        {
            await Publish($"warm-num-{attempt}", "5");
            await Publish($"warm-str-{attempt}", "\"5\"");
            var deadline = FidelityTime.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(10))
            {
                seenNum.UnionWith(await Ids(ctx, numUrl));
                seenStr.UnionWith(await Ids(ctx, strUrl));
                if (WarmNum() && WarmStr())
                {
                    break;
                }
            }
        }

        Ensure(WarmNum(), $"the numeric-policy queue never received a JSON-number body; got {Py.Repr(SortedSet(seenNum))}");
        Ensure(WarmStr(), $"the string-policy queue never received a JSON-string body; got {Py.Repr(SortedSet(seenStr))}");

        await Publish("number", "5");
        await Publish("string", "\"5\"");
        await Publish("float-number", "5.0");
        await Publish("other-number", "6");

        var start = FidelityTime.StartNew();
        var cap = Within(ctx, 20.0, 120.0, 60);
        while (!(seenNum.Contains("number") && seenNum.Contains("float-number") && seenStr.Contains("string")))
        {
            Ensure(start.Elapsed.TotalSeconds < cap,
                $"expected deliveries missing: numeric queue {Py.Repr(SortedSet(seenNum))}, string queue {Py.Repr(SortedSet(seenStr))}");
            seenNum.UnionWith(await Ids(ctx, numUrl));
            seenStr.UnionWith(await Ids(ctx, strUrl));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold the crossed deliveries' absence for three times the matched deliveries' latency.
        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            seenNum.UnionWith(await Ids(ctx, numUrl));
            seenStr.UnionWith(await Ids(ctx, strUrl));
        }

        // Both queues' counters see a copy still delayed or not yet visible to a receive.
        async Task<Dictionary<string, Dictionary<string, int>>> Depths() =>
            new() { ["num"] = await QueueCounters(ctx, numUrl), ["str"] = await QueueCounters(ctx, strUrl) };
        var depths = await Depths();
        for (var i = 0; i < 10 && depths.Values.Any(d => d.Values.Any(v => v != 0)); i++)
        {
            seenNum.UnionWith(await Ids(ctx, numUrl));
            seenStr.UnionWith(await Ids(ctx, strUrl));
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            depths = await Depths();
        }

        var gotNum = seenNum.Where(i => !i.StartsWith("warm-", StringComparison.Ordinal)).ToHashSet();
        var gotStr = seenStr.Where(i => !i.StartsWith("warm-", StringComparison.Ordinal)).ToHashSet();
        Ensure(gotNum.SetEquals(["number", "float-number"]),
            $"numeric policy delivered {Py.Repr(SortedSet(gotNum))}, expected the JSON numbers equal to 5 only");
        Ensure(gotStr.SetEquals(["string"]), $"string policy delivered {Py.Repr(SortedSet(gotStr))}, expected the JSON string \"5\" only");
        Ensure(depths.Values.All(d => d.Values.All(v => v == 0)), $"the queues still count undelivered copies: {Py.Repr(depths)}");
    }

    /// <summary>The <c>id</c> of each body one receive delivered, each message deleted.</summary>
    private static async Task<List<string>> Ids(FidelityContext ctx, string url) =>
        (await EnvelopeMessages(ctx, url, waitSeconds: 1)).Select(m => (string)JsonNode.Parse(m)!["id"]!).ToList();

    /// <summary>A queue of our own subscribed to the topic through a body-scoped <paramref name="policy"/>; returns its URL.</summary>
    private static async Task<string> FilteredQueue(FidelityContext ctx, string topicArn, string label, string policy)
    {
        var (url, arn) = await CreateQueue(ctx, $"sim2real-bodytype-{label}-", Check, topicArn);
        var sub = (await ctx.Sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = arn,
            Attributes = new() { ["FilterPolicyScope"] = "MessageBody", ["FilterPolicy"] = policy }, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        Ensure(sub.StartsWith($"{topicArn}:", StringComparison.Ordinal), $"subscription ARN {Py.Repr(sub)} is not under the topic");
        return url;
    }
}
