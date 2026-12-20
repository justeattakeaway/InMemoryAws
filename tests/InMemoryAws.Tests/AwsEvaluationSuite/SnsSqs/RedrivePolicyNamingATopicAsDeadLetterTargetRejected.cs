// Translated from behavioral/sns__sqs/check_redrive_policy_naming_a_topic_as_dead_letter_target_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.redrive-policy-naming-a-topic-as-dead-letter-target-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RedrivePolicyNamingATopicAsDeadLetterTargetRejected
{
    /// <summary>
    /// A subscription's RedrivePolicy must name an SQS queue: a topic ARN as the dead-letter target
    /// is refused on Subscribe and on SetSubscriptionAttributes, leaving no subscription or policy.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.redrive-policy-naming-a-topic-as-dead-letter-target-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var (_, queueArn) = await TaggedQueue(ctx, FidelityContext.UniqueName("sim2real-xsvc-rdp-q-"));
        var (_, dlqArn) = await TaggedQueue(ctx, FidelityContext.UniqueName("sim2real-xsvc-rdp-dlq-"));
        var topicArn = await TaggedTopic(ctx, FidelityContext.UniqueName("sim2real-xsvc-rdp-t-"));
        var otherArn = await TaggedTopic(ctx, FidelityContext.UniqueName("sim2real-xsvc-rdp-other-"));

        var badPolicy = new JsonObject { ["deadLetterTargetArn"] = otherArn }.ToJsonString();
        var goodPolicy = new JsonObject { ["deadLetterTargetArn"] = dlqArn }.ToJsonString();
        const string Reason = "RedrivePolicy: deadLetterTargetArn must be a SQS queue";
        var expected = ("InvalidParameter", $"Invalid parameter: Attributes Reason: {Reason}");

        // Refused at subscribe time, and no subscription is left behind.
        var got = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn,
            Attributes = new() { ["RedrivePolicy"] = badPolicy }, ReturnSubscriptionArn = true,
        }));
        Ensure(got == expected, $"expected Subscribe to be refused with {Py.Repr(expected)}, got {Py.Repr(got)}");
        var leftover = await SubscriptionsTo(ctx, topicArn, queueArn);
        Ensure(leftover.Count == 0, $"expected the refused Subscribe to create no subscription, got {leftover.Count}");

        // Legal neighbour: the same call naming an SQS queue succeeds and the policy reads back.
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn,
            Attributes = new() { ["RedrivePolicy"] = goodPolicy }, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));
        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes;
        Ensure(NamesDlq(stored, dlqArn),
            "expected the accepted RedrivePolicy to name the dead-letter queue, got " +
            Py.Repr(stored.GetValueOrDefault("RedrivePolicy")));

        // Refused on the live subscription too, which keeps the policy it had.
        got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = subArn, AttributeName = "RedrivePolicy", AttributeValue = badPolicy,
        }));
        var expectedSet = ("InvalidParameter", $"Invalid parameter: {Reason}");
        Ensure(got == expectedSet, $"expected SetSubscriptionAttributes to be refused with {Py.Repr(expectedSet)}, got {Py.Repr(got)}");
        var after = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes;
        Ensure(NamesDlq(after, dlqArn),
            "expected the refused update to leave the dead-letter queue in place, got " +
            Py.Repr(after.GetValueOrDefault("RedrivePolicy")));
        var listed = await SubscriptionsTo(ctx, topicArn, queueArn);
        Ensure(listed.Select(s => s.SubscriptionArn).SequenceEqual([subArn]),
            $"expected exactly the one accepted subscription for the queue, got {listed.Count}");
    }

    private static bool NamesDlq(Dictionary<string, string> attributes, string dlqArn) =>
        JsonNode.DeepEquals(JsonNode.Parse(attributes.GetValueOrDefault("RedrivePolicy") ?? "{}"), new JsonObject { ["deadLetterTargetArn"] = dlqArn });

    /// <summary>Create a tagged queue -> (url, arn), its delete registered.</summary>
    private static async Task<(string Url, string Arn)> TaggedQueue(FidelityContext ctx, string name)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new Amazon.SQS.Model.CreateQueueRequest
        {
            QueueName = name, Tags = new() { ["sim2real"] = "behavioral" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        return (url, await QueueArn(ctx, url));
    }

    private static async Task<string> TaggedTopic(FidelityContext ctx, string name)
    {
        var sns = ctx.Sns;
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Tags = [new() { Key = "sim2real", Value = "behavioral" }] })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
        return arn;
    }

    /// <summary>Every subscription of the topic whose endpoint is <paramref name="endpoint"/>.</summary>
    private static async Task<List<Subscription>> SubscriptionsTo(FidelityContext ctx, string topicArn, string endpoint) =>
        (await ByTopic(ctx, topicArn)).Where(s => s.Endpoint == endpoint).ToList();
}
