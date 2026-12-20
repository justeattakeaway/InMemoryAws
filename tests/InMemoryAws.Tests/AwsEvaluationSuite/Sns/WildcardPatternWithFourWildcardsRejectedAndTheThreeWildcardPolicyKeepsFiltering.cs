// Translated from behavioral/sns/check_wildcard_pattern_with_four_wildcards_rejected_and_the_three_wildcard_policy_keeps_filtering.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.wildcard-pattern-with-four-wildcards-rejected-and-the-three-wildcard-policy-keeps-filtering</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardPatternWithFourWildcardsRejectedAndTheThreeWildcardPolicyKeepsFiltering
{
    private const string Check = "wildcard-pattern-with-four-wildcards-rejected-and-the-three-wildcard-policy-keeps-filtering";

    private static readonly JsonNode Three = JsonNode.Parse("""{"artifact": [{"wildcard": "build-*-arm*-r*.zip"}]}""")!;

    private static readonly JsonNode Four = JsonNode.Parse("""{"artifact": [{"wildcard": "build-*-arm*-r*.z*p"}]}""")!;

    /// <summary>
    /// A filter pattern with four wildcards is refused while three are accepted, and the refusal
    /// leaves the subscription's three-wildcard policy in force, deciding which messages arrive.
    /// </summary>
    [Test]
    [DisplayName("sns.wildcard-pattern-with-four-wildcards-rejected-and-the-three-wildcard-policy-keeps-filtering")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-wc4-t-", Check);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-wc4-q-", Check, topicArn);

        var subArn = await Subscribe(ctx, topicArn, queueArn, new()
        {
            ["FilterPolicy"] = PyDumps(Three), ["RawMessageDelivery"] = "false",
        });
        var held = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(held["FilterPolicy"]), Three),
            $"the three-wildcard policy read back as {Py.Repr(held.GetValueOrDefault("FilterPolicy"))}");

        var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = subArn, AttributeName = "FilterPolicy", AttributeValue = PyDumps(Four),
        }));
        (string?, string?) expected = ("InvalidParameter",
            "Invalid parameter: Wildcard complexity too high: pattern exceeds maximum allowed " +
            "wildcards");
        Ensure(got == expected, $"a four-wildcard pattern: expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        held = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(held["FilterPolicy"]), Three),
            $"after the refusal the policy reads {Py.Repr(held.GetValueOrDefault("FilterPolicy"))}, not the prior one");

        // Each publish is tagged with its own text so arrivals can be told apart.
        (string Text, string Value)[] cases =
        [
            ("match-three", "build-7-arm64-rc1.zip"),
            ("match-four-only", "build-7-arm64-rc1.zap"),
            ("no-match", "build-7-x86-rc1.zip"),
        ];
        foreach (var (text, value) in cases)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = text, MessageAttributes = new() { ["artifact"] = StringAttribute(value) },
            });
        }

        var seen = new List<string>();
        var started = FidelityTime.StartNew();
        while (!seen.Contains("match-three") && started.Elapsed < TimeSpan.FromSeconds(60))
        {
            seen.AddRange(await EnvelopeMessages(ctx, url));
        }

        Ensure(seen.Contains("match-three"), $"the value matching the held policy never arrived; saw {Py.Repr(seen)}");
        // The withheld messages share the delivered one's path: hold for three times its latency.
        var latency = started.Elapsed.TotalSeconds;
        var settle = FidelityTime.StartNew();
        while (settle.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            seen.AddRange(await EnvelopeMessages(ctx, url));
        }

        Ensure(seen.Order(StringComparer.Ordinal).SequenceEqual(["match-three"]),
            $"only the value matching the three-wildcard policy may arrive; the queue got {Py.Repr(seen)}");
        await AssertEnvelopeQueueDrained(ctx, url, "after the three-wildcard window");
    }
}
