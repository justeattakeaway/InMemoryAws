// Translated from behavioral/sns__sqs/check_raw_message_delivery_toggled_on_one_subscription_leaves_a_sibling_subscriptions_format_untouched.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;
using SqsMessageAttributeValue = Amazon.SQS.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.raw-message-delivery-toggled-on-one-subscription-leaves-a-sibling-subscriptions-format-untouched</summary>
[Category("AwsEvaluationSuite")]
public sealed class RawMessageDeliveryToggledOnOneSubscriptionLeavesASiblingSubscriptionsFormatUntouched
{
    private const string Check = "raw-message-delivery-toggled-on-one-subscription-leaves-a-sibling-subscriptions-format-untouched";
    private const double DeliveryDeadlineS = 120.0;

    /// <summary>
    /// Flipping RawMessageDelivery on one SQS subscription switches that subscription's own
    /// deliveries (envelope, then bare body with attributes as SQS attributes, then envelope again)
    /// without ever changing the format a second, untouched subscription on the same topic receives.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.raw-message-delivery-toggled-on-one-subscription-leaves-a-sibling-subscriptions-format-untouched")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-scn-subtopic-", Check);
        var toggled = await CreateQueue(ctx, "sim2real-scn-subq-", Check, topic);
        var control = await CreateQueue(ctx, "sim2real-scn-subq-", Check, topic);
        var toggledSub = await Subscribe(ctx, topic, toggled.Arn);
        var controlSub = await Subscribe(ctx, topic, control.Arn);

        await AwaitFormat(ctx, topic, toggled.Url, control.Url, raw: false);

        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = toggledSub, AttributeName = "RawMessageDelivery", AttributeValue = "true",
        });
        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = toggledSub })).Attributes;
        Ensure(attrs["RawMessageDelivery"] == "true",
            $"the toggled subscription reads RawMessageDelivery={Py.Repr(attrs["RawMessageDelivery"])} after setting true");
        var controlAttrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = controlSub })).Attributes;
        Ensure(controlAttrs.GetValueOrDefault("RawMessageDelivery", "false") == "false",
            "the untouched sibling subscription must still read RawMessageDelivery=false, got " +
            $"{Py.Repr(controlAttrs.GetValueOrDefault("RawMessageDelivery"))}");

        await AwaitFormat(ctx, topic, toggled.Url, control.Url, raw: true);

        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = toggledSub, AttributeName = "RawMessageDelivery", AttributeValue = "false",
        });
        await AwaitFormat(ctx, topic, toggled.Url, control.Url, raw: false);
    }

    /// <summary>
    /// Publish fresh markers until the toggled queue sees one in the wanted format; on every
    /// iteration, every message the untouched control queue returns is asserted to still be the SNS envelope.
    /// </summary>
    private static async Task AwaitFormat(FidelityContext ctx, string topic, string toggledUrl, string controlUrl, bool raw)
    {
        var sns = ctx.Sns;
        var stage = raw ? "raw" : "envelope";
        var sent = new Dictionary<string, string>();
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            Ensure(deadline.Elapsed.TotalSeconds <= DeliveryDeadlineS,
                $"no publish arrived at the toggled queue in the {stage} format within " +
                $"{DeliveryDeadlineS}s; sent {Py.Repr(SortedSet(sent.Values))}");
            var marker = FidelityContext.UniqueName($"sim2real-{stage}-");
            sent[(await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic, Message = marker,
                MessageAttributes = new() { ["stage"] = new SnsMessageAttributeValue { DataType = "String", StringValue = stage } },
            })).MessageId] = marker;

            foreach (var m in await ReceiveAndDelete(ctx, controlUrl, waitSeconds: 2, messageAttributeNames: ["All"]))
            {
                var body = m.Body;
                Ensure(body.StartsWith('{') && Get(JsonNode.Parse(body)!.AsObject(), "Type") == "Notification",
                    "the untouched sibling subscription must never receive a raw body, even while " +
                    $"the toggled subscription's format is in flux, got {Py.Repr(body[..Math.Min(200, body.Length)])}");
            }

            foreach (var m in await ReceiveAndDelete(ctx, toggledUrl, waitSeconds: 2, messageAttributeNames: ["All"]))
            {
                var body = m.Body;
                if (raw && sent.ContainsValue(body))
                {
                    Ensure(IsStage(m.MessageAttributes, "raw"),
                        "raw delivery must hand the publish's attribute over as an SQS message " +
                        $"attribute, got {Py.Repr(m.MessageAttributes?.ToDictionary(kv => kv.Key, kv => (kv.Value.DataType, kv.Value.StringValue)))}");
                    return;
                }

                if (!raw && body.StartsWith('{'))
                {
                    var env = JsonNode.Parse(body)!.AsObject();
                    var mid = Get(env, "MessageId");
                    if (mid is not null && sent.TryGetValue(mid, out var published))
                    {
                        Ensure(Get(env, "Message") == published,
                            $"the envelope for {mid} carries Message {Py.Repr(Get(env, "Message"))}, published {Py.Repr(published)}");
                        var want = new JsonObject { ["stage"] = new JsonObject { ["Type"] = "String", ["Value"] = stage } };
                        Ensure(JsonNode.DeepEquals(env["MessageAttributes"], want),
                            $"the envelope must carry the publish's attribute, got {ReprJson(env["MessageAttributes"])}");
                        return;
                    }
                }
            }
        }
    }

    /// <summary>The SQS message attributes are exactly <c>{"stage": {"StringValue": stage, "DataType": "String"}}</c>.</summary>
    private static bool IsStage(Dictionary<string, SqsMessageAttributeValue>? attributes, string stage) =>
        attributes is { Count: 1 } && attributes.TryGetValue("stage", out var v) && v.DataType == "String" && v.StringValue == stage
        && v.BinaryValue is null && (v.StringListValues ?? []).Count == 0 && (v.BinaryListValues ?? []).Count == 0;
}
