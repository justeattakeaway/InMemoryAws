using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the topic <c>DeliveryPolicy</c> checks share: setting the policy, and reading one member of
/// the stored or the effective policy until it has the value just set.
/// </summary>
public static class SnsTopicDeliveryPolicyReads
{
    /// <summary>SetTopicAttributes <c>DeliveryPolicy</c>.</summary>
    public static Task<SetTopicAttributesResponse> SetDeliveryPolicy(FidelityContext ctx, string topicArn, string policy)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.Sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "DeliveryPolicy", AttributeValue = policy,
        });
    }

    /// <summary>
    /// <c>json.loads(attributes.get(attribute) or "{}").get("http", {}).get(policy, {}).get(member)</c>;
    /// <paramref name="attribute"/> is <c>DeliveryPolicy</c> or <c>EffectiveDeliveryPolicy</c>.
    /// </summary>
    public static async Task<JsonNode?> HttpPolicyMember(FidelityContext ctx, string topicArn, string attribute, string policy, string member)
    {
        var raw = (await TopicAttributes(ctx, topicArn)).GetValueOrDefault(attribute);
        return JsonNode.Parse(string.IsNullOrEmpty(raw) ? "{}" : raw)!["http"]?[policy]?[member];
    }

    /// <summary>
    /// Re-read <see cref="HttpPolicyMember"/> every second until it is <paramref name="want"/>, for
    /// max(5 s, min(60 s, time left - 30 s)); then fail with <paramref name="never"/> of the last value.
    /// </summary>
    public static async Task AwaitHttpPolicyMember(
        FidelityContext ctx, string topicArn, string attribute, string policy, string member, JsonNode want, Func<string, string> never)
    {
        ArgumentNullException.ThrowIfNull(never);
        var budget = BoundedWait(ctx, floor: 5.0, cap: 60.0, reserve: 30.0);
        var stop = FidelityTime.StartNew();
        var value = await HttpPolicyMember(ctx, topicArn, attribute, policy, member);
        while (!JsonNode.DeepEquals(value, want))
        {
            if (stop.Elapsed.TotalSeconds > budget)
            {
                throw Fail(never(SnsFidelity.ReprJson(value)));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            value = await HttpPolicyMember(ctx, topicArn, attribute, policy, member);
        }
    }

    /// <summary>
    /// The <c>defaultHealthyRetryPolicy</c> an attribute holds; fails with <paramref name="missing"/>
    /// of the raw value when the topic reports none.
    /// </summary>
    public static async Task<JsonObject> HealthyRetryPolicy(FidelityContext ctx, string topicArn, string attribute, Func<string, string> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        var raw = (await TopicAttributes(ctx, topicArn)).GetValueOrDefault(attribute);
        Ensure(!string.IsNullOrEmpty(raw), missing(Py.Repr(raw)));
        return JsonNode.Parse(raw)!["http"]!["defaultHealthyRetryPolicy"]!.AsObject();
    }
}
