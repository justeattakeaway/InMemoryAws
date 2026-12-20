// Translated from behavioral/sns__sqs/check_redrive_policy_without_a_dead_letter_target_rejected_and_the_prior_queue_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.redrive-policy-without-a-dead-letter-target-rejected-and-the-prior-queue-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class RedrivePolicyWithoutADeadLetterTargetRejectedAndThePriorQueueKept
{
    /// <summary>
    /// A RedrivePolicy with no deadLetterTargetArn is refused on a live SQS subscription, which keeps
    /// its dead-letter queue; moving the policy to a second queue is accepted and reads back.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.redrive-policy-without-a-dead-letter-target-rejected-and-the-prior-queue-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var targetArn = await MakeQueue(ctx, FidelityContext.UniqueName("sim2real-xsvc-nodlt-q-"));
        var firstDlq = await MakeQueue(ctx, FidelityContext.UniqueName("sim2real-xsvc-nodlt-a-"));
        var secondDlq = await MakeQueue(ctx, FidelityContext.UniqueName("sim2real-xsvc-nodlt-b-"));
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-nodlt-t-"), Tags = [new() { Key = "sim2real", Value = "behavioral" }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = targetArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["RedrivePolicy"] = new JsonObject { ["deadLetterTargetArn"] = firstDlq }.ToJsonString() },
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));
        var redrive = await Redrive(ctx, subArn);
        Ensure(Names(redrive, firstDlq),
            $"expected the new subscription to hold its first dead-letter queue, got {ReprJson(redrive)}");

        var expected = ("InvalidParameter", "Invalid parameter: RedrivePolicy: Missing deadLetterTargetArn attribute");
        var got = await Refusal(() => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = subArn, AttributeName = "RedrivePolicy", AttributeValue = "{}",
        }));
        Ensure(got == expected, $"expected an empty RedrivePolicy to be refused with {Py.Repr(expected)}, got {Py.Repr(got)}");
        redrive = await Redrive(ctx, subArn);
        Ensure(Names(redrive, firstDlq),
            $"expected the refused update to keep the first dead-letter queue, got {ReprJson(redrive)}");

        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = subArn, AttributeName = "RedrivePolicy",
            AttributeValue = new JsonObject { ["deadLetterTargetArn"] = secondDlq }.ToJsonString(),
        });
        redrive = await Redrive(ctx, subArn);
        Ensure(Names(redrive, secondDlq),
            $"expected the accepted update to name the second dead-letter queue, got {ReprJson(redrive)}");
    }

    private static bool Names(JsonNode? redrive, string dlqArn) =>
        JsonNode.DeepEquals(redrive, new JsonObject { ["deadLetterTargetArn"] = dlqArn });

    /// <summary>A tagged standard queue whose delete is registered; returns its ARN.</summary>
    private static async Task<string> MakeQueue(FidelityContext ctx, string name)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = "behavioral" } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        return await QueueArn(ctx, url);
    }

    /// <summary>The subscription's RedrivePolicy, parsed, or null when it has none.</summary>
    private static async Task<JsonNode?> Redrive(FidelityContext ctx, string subArn)
    {
        var raw = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn }))
            .Attributes?.GetValueOrDefault("RedrivePolicy");
        return string.IsNullOrEmpty(raw) ? null : JsonNode.Parse(raw);
    }
}
