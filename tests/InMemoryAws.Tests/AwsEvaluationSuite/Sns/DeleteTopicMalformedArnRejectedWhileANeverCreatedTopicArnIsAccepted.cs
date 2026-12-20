// Translated from behavioral/sns/check_delete_topic_malformed_arn_rejected_while_a_never_created_topic_arn_is_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.delete-topic-malformed-arn-rejected-while-a-never-created-topic-arn-is-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteTopicMalformedArnRejectedWhileANeverCreatedTopicArnIsAccepted
{
    /// <summary>
    /// DeleteTopic refuses a TopicArn that is not an ARN and leaves the caller's topic in place,
    /// but answers success for a well-formed ARN naming a topic that never existed, creating nothing.
    /// </summary>
    [Test]
    [DisplayName("sns.delete-topic-malformed-arn-rejected-while-a-never-created-topic-arn-is-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var kept = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-sns-delarn-"), Tags = [new() { Key = "sim2real", Value = "delete-topic-arn" }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = kept }), "NotFound"));

        var (code, message) = await Refusal(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = "sim2real-not-an-arn" }));
        Ensure((code, message) == ("InvalidParameter", "Invalid parameter: TopicArn Reason: An ARN must have at least 6 elements, not 1"),
            $"DeleteTopic of a malformed TopicArn gave {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = kept })).Attributes["TopicArn"] == kept,
            "the caller's topic changed after the refused delete");

        // The never-created topic shares the kept topic's partition, Region and account.
        var absent = kept[..kept.LastIndexOf(':')] + ":" + FidelityContext.UniqueName("sim2real-sns-never-");
        var status = (int)(await sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = absent })).HttpStatusCode;
        Ensure(status == 200, $"DeleteTopic of a never-created topic answered HTTP {Py.Repr(status)}");
        (code, message) = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = absent }));
        Ensure((code, message) == ("NotFound", "Topic does not exist"),
            $"reading the never-created topic after its delete gave {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(!await Listed(sns, absent), "deleting a never-created topic made it appear in ListTopics");

        await sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = kept });
        (code, message) = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = kept }));
        Ensure((code, message) == ("NotFound", "Topic does not exist"),
            $"reading the deleted topic gave {Py.Repr(code)}: {Py.Repr(message)}");
    }

    private static async Task<bool> Listed(AmazonSimpleNotificationServiceClient sns, string arn)
    {
        await foreach (var page in sns.Paginators.ListTopics(new ListTopicsRequest()).Responses)
        {
            if ((page.Topics ?? []).Any(t => t.TopicArn == arn))
            {
                return true;
            }
        }

        return false;
    }
}
