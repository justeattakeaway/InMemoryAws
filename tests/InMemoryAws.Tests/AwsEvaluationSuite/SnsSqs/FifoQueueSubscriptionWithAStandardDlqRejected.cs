// Translated from behavioral/sns__sqs/check_fifo_queue_subscription_with_a_standard_dlq_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-queue-subscription-with-a-standard-dlq-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoQueueSubscriptionWithAStandardDlqRejected
{
    private const string Check = "fifo-queue-subscription-with-a-standard-dlq-rejected";

    private const string RefusalMessage =
        "Invalid parameter: Attributes Reason: RedrivePolicy: must use a FIFO queue as DLQ " +
        "for a FIFO Subscription to a FIFO Topic.";

    /// <summary>
    /// A FIFO queue subscribed to a FIFO topic must name a FIFO DLQ: a standard DLQ is refused
    /// with InvalidParameter and no subscription is made, while a FIFO DLQ is accepted.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-queue-subscription-with-a-standard-dlq-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var @base = FidelityContext.UniqueName("sim2real-xsvc-fifo-dlq-");

        var (_, stdDlq) = await NamedQueue(ctx, $"{@base}-sdlq", Check);
        var (_, fifoDlq) = await NamedQueue(ctx, $"{@base}-fdlq.fifo", Check, fifo: true);
        var (_, controlEp) = await NamedQueue(ctx, $"{@base}-ep1.fifo", Check, fifo: true);
        var (_, refusedEp) = await NamedQueue(ctx, $"{@base}-ep2.fifo", Check, fifo: true);

        var topicName = $"{@base}.fifo";
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = topicName, Attributes = new() { ["FifoTopic"] = "true" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));
        EnsureTopicArn(ctx, topicArn, topicName);

        // Control: the FIFO endpoint with a FIFO DLQ is accepted and stores the policy.
        var control = await SubscribeWithDlq(ctx, topicArn, controlEp, fifoDlq);
        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = control })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(attrs["RedrivePolicy"]), new JsonObject { ["deadLetterTargetArn"] = fifoDlq }),
            $"control subscription stored RedrivePolicy {Py.Repr(attrs.GetValueOrDefault("RedrivePolicy"))}");

        // The one break: a standard DLQ for a FIFO endpoint.
        var (result, error) = await FidelityContext.Capture(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = refusedEp,
            Attributes = new() { ["RedrivePolicy"] = new JsonObject { ["deadLetterTargetArn"] = stdDlq }.ToJsonString() },
            ReturnSubscriptionArn = true,
        }));
        if (error is null)
        {
            throw Fail($"the subscription was accepted: {result!.SubscriptionArn}");
        }

        var got = (error.Code, error.Message);
        Ensure(got == ("InvalidParameter", RefusalMessage), $"a standard DLQ for a FIFO endpoint gave {Py.Repr(got)}");

        var listed = await Listed(ctx, topicArn, controlEp);
        Ensure(!listed.Contains(refusedEp),
            $"the refused endpoint is listed under the topic anyway: {Py.Repr(listed.Order(StringComparer.Ordinal).ToList())}");

        // The same endpoint with a FIFO DLQ is accepted.
        var restored = await SubscribeWithDlq(ctx, topicArn, refusedEp, fifoDlq);
        attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = restored })).Attributes;
        Ensure(attrs["Endpoint"] == refusedEp
            && JsonNode.DeepEquals(JsonNode.Parse(attrs["RedrivePolicy"]), new JsonObject { ["deadLetterTargetArn"] = fifoDlq }),
            $"the restored subscription reads back as {Py.Repr(attrs)}");
    }

    private static async Task<string> SubscribeWithDlq(FidelityContext ctx, string topicArn, string endpoint, string dlqArn)
    {
        var sns = ctx.Sns;
        var sub = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = endpoint,
            Attributes = new() { ["RedrivePolicy"] = new JsonObject { ["deadLetterTargetArn"] = dlqArn }.ToJsonString() },
            ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));
        EnsureSubscriptionArn(topicArn, sub);
        return sub;
    }

    /// <summary>Poll the topic's subscriptions until <paramref name="want"/> is listed; return the endpoints listed.</summary>
    private static async Task<HashSet<string>> Listed(FidelityContext ctx, string topicArn, string want)
    {
        var budget = Budget(ctx, 20.0, 90.0, 30);
        var started = FidelityTime.StartNew();
        while (true)
        {
            var found = await TopicEndpoints(ctx, topicArn);
            if (found.Contains(want))
            {
                return found;
            }

            if (started.Elapsed > budget)
            {
                throw Fail($"{Py.Repr(want)} never listed under the topic; saw {Py.Repr(found.Order(StringComparer.Ordinal).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
