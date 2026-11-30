// Translated from behavioral/sns__sqs/check_message_body_suffix_filter_withholds_case_trailing_and_path_mismatches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-suffix-filter-withholds-case-trailing-and-path-mismatches</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodySuffixFilterWithholdsCaseTrailingAndPathMismatches
{
    private const string Check = "message-body-suffix-filter-withholds-case-trailing-and-path-mismatches";

    private static JsonObject Policy() =>
        new() { ["file"] = new JsonObject { ["name"] = new JsonArray(new JsonObject { ["suffix"] = ".png" }) } };

    // label -> (payload fields beside the id, whether the suffix filter must deliver it)
    private static readonly (string Label, Func<JsonObject> Fields, bool Delivers)[] Bodies =
    [
        ("plain-match", () => new() { ["file"] = new JsonObject { ["name"] = "cat.png" } }, true),
        ("bare-suffix", () => new() { ["file"] = new JsonObject { ["name"] = ".png" } }, true),
        ("array-one-matches", () => new() { ["file"] = new JsonObject { ["name"] = new JsonArray("notes.txt", "dog.png") } }, true),
        ("upper-case", () => new() { ["file"] = new JsonObject { ["name"] = "cat.PNG" } }, false),
        ("trailing-text", () => new() { ["file"] = new JsonObject { ["name"] = "cat.png.bak" } }, false),
        ("wrong-path", () => new() { ["name"] = "cat.png" }, false),
    ];

    /// <summary>
    /// Under scope MessageBody, <c>file.name</c> <c>{"suffix": ".png"}</c> delivers a name ending .png (the
    /// bare suffix, one array element) and withholds .PNG, text after .png and the key elsewhere.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-suffix-filter-withholds-case-trailing-and-path-mismatches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-sfx-", Check);
        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-sfx-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-sfx-c-", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, filteredArn, new()
        {
            ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy().ToJsonString(), ["FilterPolicyScope"] = "MessageBody",
        });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        var read = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(read["FilterPolicyScope"] == "MessageBody",
            $"the subscription reported scope {Py.Repr(read["FilterPolicyScope"])}, expected 'MessageBody'");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(read["FilterPolicy"]), Policy()),
            $"the subscription reported FilterPolicy {Py.Repr(read["FilterPolicy"])}, expected {ReprJson(Policy())}");

        await AwaitLive(ctx, topicArn, filteredUrl, FidelityContext.UniqueName("warm-"));

        var labelOf = Bodies.ToDictionary(_ => FidelityContext.UniqueName("b-"), b => b.Label);
        var fieldsOf = Bodies.ToDictionary(b => b.Label);
        var must = labelOf.Where(kv => fieldsOf[kv.Value].Delivers).Select(kv => kv.Key).ToHashSet();
        var begin = FidelityTime.StartNew();
        foreach (var (ident, label) in labelOf)
        {
            var body = new JsonObject { ["id"] = ident };
            foreach (var (k, v) in fieldsOf[label].Fields())
            {
                body[k] = v?.DeepClone();
            }

            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body.ToJsonString() });
        }

        var sent = labelOf.Keys.ToHashSet();
        var control = new HashSet<string>();
        var filtered = new HashSet<string>();
        while (!control.SetEquals(sent) || !must.IsSubsetOf(filtered))
        {
            Ensure(begin.Elapsed.TotalSeconds <= 120,
                $"after 120 s the control queue had {control.Count}/{sent.Count} bodies and the " +
                $"filtered queue {filtered.Intersect(must).Count()}/{must.Count} of the matching ones");
            control.UnionWith((await Ids(ctx, controlUrl)).Intersect(sent));
            filtered.UnionWith((await Ids(ctx, filteredUrl)).Intersect(sent));
        }

        var elapsed = begin.Elapsed.TotalSeconds;

        // A withheld body would have travelled as fast as the control's: watch three times that long.
        var watch = FidelityTime.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * elapsed)))
        {
            filtered.UnionWith((await Ids(ctx, filteredUrl)).Intersect(sent));
        }

        var leaked = filtered.Except(must).Select(i => labelOf[i]).Order(StringComparer.Ordinal).ToList();
        Ensure(leaked.Count == 0, $"the suffix filter delivered bodies it must withhold: {Py.Repr(leaked)}");
        var delivered = filtered.Select(i => labelOf[i]).Order(StringComparer.Ordinal).ToList();
        var expected = Bodies.Where(b => b.Delivers).Select(b => b.Label).Order(StringComparer.Ordinal).ToList();
        Ensure(delivered.SequenceEqual(expected), $"the suffix filter delivered {Py.Repr(delivered)}; expected {Py.Repr(expected)}");
        Ensure(control.SetEquals(sent), $"the unfiltered subscription received {control.Count} of {sent.Count} bodies");
    }

    /// <summary>One long poll: delete every message received and return the ids their JSON bodies carry.</summary>
    private static async Task<HashSet<string>> Ids(FidelityContext ctx, string url) =>
        (await PollLabels(ctx, url, m => (string)JsonNode.Parse(m.Body)!["id"]!)).ToHashSet();

    /// <summary>Publish a matching body until the filtered queue has one, so the subscription is live.</summary>
    private static async Task AwaitLive(FidelityContext ctx, string topicArn, string url, string marker)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await ctx.Sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = new JsonObject { ["id"] = marker, ["file"] = new JsonObject { ["name"] = "warm.png" } }.ToJsonString(),
            });
            var limit = FidelityTime.StartNew();
            while (limit.Elapsed < TimeSpan.FromSeconds(20))
            {
                if ((await Ids(ctx, url)).Contains(marker))
                {
                    return;
                }
            }
        }

        throw Fail("the filtered subscription never delivered the matching warm-up body");
    }
}
