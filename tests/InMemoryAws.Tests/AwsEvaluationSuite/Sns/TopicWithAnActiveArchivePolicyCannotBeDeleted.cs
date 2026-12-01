// Translated from behavioral/sns/check_topic_with_an_active_archive_policy_cannot_be_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-with-an-active-archive-policy-cannot-be-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicWithAnActiveArchivePolicyCannotBeDeleted
{
    private const string Check = "topic-with-an-active-archive-policy-cannot-be-deleted";

    /// <summary>
    /// DeleteTopic refuses a FIFO topic whose archive policy is active and the topic stays
    /// readable; once the policy is cleared with {} the same DeleteTopic succeeds.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-with-an-active-archive-policy-cannot-be-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await SnsFidelity.CreateTopic(ctx, "sim2real-behav-sns-archdel-", Check, fifo: true,
            attributes: new() { ["ArchivePolicy"] = new JsonObject { ["MessageRetentionPeriod"] = "2" }.ToJsonString() });
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = "kept", MessageGroupId = "g", MessageDeduplicationId = "d1" });

        var (code, _) = await SnsFidelity.Refusal(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));
        Ensure(code == "InvalidState", $"DeleteTopic of an archiving topic gave {Py.Repr(code)}, expected InvalidState");
        var raw = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes["ArchivePolicy"];
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(raw), new JsonObject { ["MessageRetentionPeriod"] = "2" }),
            $"the refused delete changed the archive policy to {Py.Repr(System.Text.Json.JsonDocument.Parse(raw).RootElement)}");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topic, AttributeName = "ArchivePolicy", AttributeValue = "{}" });
        await sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic });
        var (code2, message) = await SnsFidelity.Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic }));
        Ensure((code2, message) == ("NotFound", "Topic does not exist"),
            $"after clearing the policy DeleteTopic must remove the topic; got {Py.Repr(code2)} {Py.Repr(message)}");
    }
}
