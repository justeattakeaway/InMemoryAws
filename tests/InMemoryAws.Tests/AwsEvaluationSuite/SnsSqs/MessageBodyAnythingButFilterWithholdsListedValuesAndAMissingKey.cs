// Translated from behavioral/sns__sqs/check_message_body_anything_but_filter_withholds_listed_values_and_a_missing_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-anything-but-filter-withholds-listed-values-and-a-missing-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyAnythingButFilterWithholdsListedValuesAndAMissingKey
{
    private const string Check = "message-body-anything-but-filter-withholds-listed-values-and-a-missing-key";

    private static readonly JsonObject Policy = new() { ["status"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonArray("cancelled", "void") }) };

    // name -> (body fields beside the id, whether anything-but must deliver it)
    private static readonly (string Name, Func<JsonObject> Fields, bool Delivered)[] Payloads =
    [
        ("unlisted", () => new() { ["status"] = "shipped" }, true),
        ("listed-value-other-case", () => new() { ["status"] = "Cancelled" }, true),
        ("array-with-unlisted", () => new() { ["status"] = new JsonArray("cancelled", "shipped") }, true),
        ("listed-first", () => new() { ["status"] = "cancelled" }, false),
        ("listed-second", () => new() { ["status"] = "void" }, false),
        ("array-only-listed", () => new() { ["status"] = new JsonArray("void") }, false),
        ("key-absent", () => new() { ["state"] = "shipped" }, false),
    ];

    /// <summary>
    /// Under scope MessageBody, <c>{"anything-but": ["cancelled", "void"]}</c> withholds a listed status,
    /// an array of only listed ones and a body without the key; another casing of a listed value or
    /// an array holding an unlisted element is delivered.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-anything-but-filter-withholds-listed-values-and-a-missing-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-abut-", Check);
        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-abut-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-abut-c-", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, filteredArn, new()
        {
            ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy.ToJsonString(), ["FilterPolicyScope"] = "MessageBody",
        });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(attrs["FilterPolicyScope"] == "MessageBody", $"scope read back as {Py.Repr(attrs["FilterPolicyScope"])}, expected 'MessageBody'");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(attrs["FilterPolicy"]), Policy),
            $"policy read back as {Py.Repr(attrs["FilterPolicy"])}, expected {{'status': [{{'anything-but': ['cancelled', 'void']}}]}}");

        await MakeLive(ctx, topicArn, filteredUrl, FidelityContext.UniqueName("warm-"));

        var nameOf = Payloads.ToDictionary(_ => FidelityContext.UniqueName("s-"), p => p.Name);
        var deliver = nameOf.Where(n => Payloads.First(p => p.Name == n.Value).Delivered).Select(n => n.Key).ToHashSet();
        var tStart = FidelityTime.StartNew();
        foreach (var (ident, name) in nameOf)
        {
            var body = new JsonObject { ["id"] = ident };
            foreach (var (key, value) in Payloads.First(p => p.Name == name).Fields())
            {
                body[key] = value?.DeepClone();
            }

            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body.ToJsonString() });
        }

        var atControl = new HashSet<string>();
        var atFiltered = new HashSet<string>();
        while (!atControl.SetEquals(nameOf.Keys) || !deliver.IsSubsetOf(atFiltered))
        {
            if (tStart.Elapsed > TimeSpan.FromSeconds(120))
            {
                throw Fail($"after 120 s the control queue had {atControl.Count}/{nameOf.Count} bodies and " +
                           $"the filtered queue {atFiltered.Intersect(deliver).Count()}/{deliver.Count} deliverable ones");
            }

            atControl.UnionWith((await Arrived(ctx, controlUrl)).Where(nameOf.ContainsKey));
            atFiltered.UnionWith((await Arrived(ctx, filteredUrl)).Where(nameOf.ContainsKey));
        }

        var trip = tStart.Elapsed.TotalSeconds;

        // Withheld bodies shared the control's trip; watch the filtered queue for three of them.
        var close = FidelityTime.StartNew();
        while (close.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * trip)))
        {
            atFiltered.UnionWith((await Arrived(ctx, filteredUrl)).Where(nameOf.ContainsKey));
        }

        var leaked = atFiltered.Except(deliver).Select(i => nameOf[i]).Order(StringComparer.Ordinal).ToList();
        Ensure(leaked.Count == 0, $"anything-but delivered bodies it must withhold: {Py.Repr(leaked)}");
        var got = atFiltered.Select(i => nameOf[i]).Order(StringComparer.Ordinal).ToList();
        var want = Payloads.Where(p => p.Delivered).Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
        Ensure(got.SequenceEqual(want), $"anything-but delivered {Py.Repr(got)}; expected {Py.Repr(want)}");
        Ensure(atControl.SetEquals(nameOf.Keys), $"the unfiltered subscription received {atControl.Count} of {nameOf.Count} bodies");
    }

    /// <summary>Long-poll once, delete the batch and return the <c>id</c> of each JSON body.</summary>
    private static async Task<HashSet<string>> Arrived(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2, batchDelete: true)).Select(m => (string)JsonNode.Parse(m.Body)!["id"]!).ToHashSet();

    /// <summary>Publish an unlisted status until the filtered queue holds it.</summary>
    private static async Task MakeLive(FidelityContext ctx, string topicArn, string url, string marker)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await ctx.Sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = new JsonObject { ["id"] = marker, ["status"] = "packed" }.ToJsonString() });
            var until = FidelityTime.StartNew();
            while (until.Elapsed < TimeSpan.FromSeconds(20))
            {
                if ((await Arrived(ctx, url)).Contains(marker))
                {
                    return;
                }
            }
        }

        throw Fail("the filtered queue never received the warm-up with an unlisted status");
    }
}
