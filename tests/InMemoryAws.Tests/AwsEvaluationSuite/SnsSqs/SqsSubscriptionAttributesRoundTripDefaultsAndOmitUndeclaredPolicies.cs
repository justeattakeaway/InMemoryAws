// Translated from behavioral/sns__sqs/check_sqs_subscription_attributes_round_trip_defaults_and_omit_undeclared_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.sqs-subscription-attributes-round-trip-defaults-and-omit-undeclared-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class SqsSubscriptionAttributesRoundTripDefaultsAndOmitUndeclaredPolicies
{
    private const string Check = "sqs-subscription-attributes-round-trip-defaults-and-omit-undeclared-policies";

    /// <summary>
    /// A RedrivePolicy declared in Subscribe's own Attributes reads back at once with no
    /// separate SetSubscriptionAttributes write, the confirmation and delivery defaults hold
    /// regardless, and FilterPolicy, FilterPolicyScope and DeliveryPolicy stay absent, undeclared.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.sqs-subscription-attributes-round-trip-defaults-and-omit-undeclared-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var q = await MakeQueue(ctx, tag: Check);
        var dlq = await MakeQueue(ctx, tag: Check);
        var redrive = new JsonObject { ["deadLetterTargetArn"] = dlq.Arn };
        var arn = await MakeSubscription(ctx, topic, "sqs", q.Arn, attributes: new() { ["RedrivePolicy"] = redrive.ToJsonString() });

        var attrs = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = arn })).Attributes;

        var declared = new[] { "SubscriptionArn", "TopicArn", "Protocol", "Endpoint", "Owner" }.ToDictionary(k => k, attrs.GetValueOrDefault);
        var want = new Dictionary<string, string?>
        {
            ["SubscriptionArn"] = arn, ["TopicArn"] = topic, ["Protocol"] = "sqs", ["Endpoint"] = q.Arn, ["Owner"] = ctx.Account,
        };
        Ensure(Py.Equal(declared, want), $"the subscription's identity attributes are {Py.Repr(declared)}, expected {Py.Repr(want)}");

        var defaults = new[] { "PendingConfirmation", "ConfirmationWasAuthenticated", "RawMessageDelivery" }.ToDictionary(k => k, attrs.GetValueOrDefault);
        Ensure(Py.Equal(defaults, new Dictionary<string, string?>
        {
            ["PendingConfirmation"] = "false", ["ConfirmationWasAuthenticated"] = "true", ["RawMessageDelivery"] = "false",
        }),
            "a RedrivePolicy declared at Subscribe time must not disturb the confirmation or " +
            $"delivery defaults, got {Py.Repr(defaults)}");

        var gotRedrive = JsonNode.Parse(string.IsNullOrEmpty(attrs.GetValueOrDefault("RedrivePolicy")) ? "{}" : attrs["RedrivePolicy"]);
        Ensure(JsonNode.DeepEquals(gotRedrive, redrive),
            "the RedrivePolicy declared at Subscribe time should read back without a separate " +
            $"SetSubscriptionAttributes call, got {ReprJson(gotRedrive)}, expected {ReprJson(redrive)}");

        var invented = new[] { "FilterPolicy", "FilterPolicyScope", "DeliveryPolicy" }.Where(attrs.ContainsKey).Order(StringComparer.Ordinal).ToList();
        Ensure(invented.Count == 0,
            $"undeclared attributes {Py.Repr(invented)} are present on a subscription that declared only " +
            $"RedrivePolicy: {Py.Repr(invented.ToDictionary(k => k, k => attrs[k]))}");
    }
}
