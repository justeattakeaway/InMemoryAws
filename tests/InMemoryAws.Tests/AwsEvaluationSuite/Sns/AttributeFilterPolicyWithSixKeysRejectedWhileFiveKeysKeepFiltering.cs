// Translated from behavioral/sns/check_attribute_filter_policy_with_six_keys_rejected_while_five_keys_keep_filtering.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.attribute-filter-policy-with-six-keys-rejected-while-five-keys-keep-filtering</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeFilterPolicyWithSixKeysRejectedWhileFiveKeysKeepFiltering
{
    private const string Check = "attribute-filter-policy-with-six-keys-rejected-while-five-keys-keep-filtering";

    private static readonly string[] Keys = ["region", "tier", "colour", "size", "channel"];

    private static readonly string Five = PyDumps(PolicyOf(Keys));

    private static readonly string Six = PyDumps(PolicyOf([.. Keys, "flavour"]));

    /// <summary>
    /// An attribute-scope filter policy holds at most five keys: five filter delivery, a sixth key
    /// is refused with InvalidParameter, and the stored five-key policy goes on deciding delivery.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns.attribute-filter-policy-with-six-keys-rejected-while-five-keys-keep-filtering")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-fp-keys-"), Check);
        var (url, qarn) = await CreateQueue(ctx, "sim2real-fp-keys-", Check, topic);
        var sub = await Subscribe(ctx, topic, qarn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Five });

        var stored = await StoredFilterPolicy(ctx, sub);
        Ensure(JsonNode.DeepEquals(stored, JsonNode.Parse(Five)), $"the five-key policy read back as {ReprJson(stored)}");

        var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = Six,
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: FilterPolicy: Filter policy can not have more than 5 keys"),
            $"a six-key policy was refused as {Py.Repr(got)}");
        var kept = await StoredFilterPolicy(ctx, sub);
        Ensure(JsonNode.DeepEquals(kept, JsonNode.Parse(Five)), $"the refused six-key policy changed the stored policy to {ReprJson(kept)}");

        var start = FidelityTime.StartNew();

        // Matches the five stored keys but not the refused sixth: delivered only if the refusal held.
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = "outside-the-sixth-key",
            MessageAttributes = new(Matching()) { ["flavour"] = StringAttribute("flavour-other") },
        });
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = "one-key-off",
            MessageAttributes = new(Matching()) { ["size"] = StringAttribute("size-other") },
        });
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = "all-five-match", MessageAttributes = Matching() });

        List<string> wanted = ["all-five-match", "outside-the-sixth-key"];
        var budget = Within(ctx, 5.0, 90.0, 30.0);
        var deadline = FidelityTime.StartNew();
        var seen = new HashSet<string>();
        while (!seen.IsSupersetOf(wanted))
        {
            if (Past(deadline, budget))
            {
                throw Fail($"waited for {Py.Repr(wanted)}; the queue gave {Py.Repr(SortedSet(seen))}");
            }

            seen.UnionWith(await TakeBodies(ctx, url));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Standard topics do not order deliveries, so the withheld message's absence is held over a
        // window sized from this run's own measured delivery latency, not bounded by the matches.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            seen.UnionWith(await TakeBodies(ctx, url));
        }

        Ensure(!seen.Contains("one-key-off"), $"a message failing one of the five keys was delivered: {Py.Repr(SortedSet(seen))}");
        Ensure(seen.SetEquals(wanted), $"the five-key policy delivered {Py.Repr(SortedSet(seen))}");
    }

    private static JsonObject PolicyOf(IEnumerable<string> keys)
    {
        var policy = new JsonObject();
        foreach (var key in keys)
        {
            policy[key] = new JsonArray($"{key}-ok");
        }

        return policy;
    }

    private static Dictionary<string, MessageAttributeValue> Matching() => Keys.ToDictionary(k => k, k => StringAttribute($"{k}-ok"));
}
