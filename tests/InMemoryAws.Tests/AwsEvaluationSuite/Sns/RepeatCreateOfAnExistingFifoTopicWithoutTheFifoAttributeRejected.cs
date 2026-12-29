// Translated from behavioral/sns/check_repeat_create_of_an_existing_fifo_topic_without_the_fifo_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.repeat-create-of-an-existing-fifo-topic-without-the-fifo-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RepeatCreateOfAnExistingFifoTopicWithoutTheFifoAttributeRejected
{
    /// <summary>
    /// Repeating CreateTopic for an existing FIFO topic without FifoTopic "true" is refused, the
    /// topic stays FIFO, and the repeat that names FifoTopic "true" returns the same ARN.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_CreateTopic.html
    /// </summary>
    [Test]
    [DisplayName("sns.repeat-create-of-an-existing-fifo-topic-without-the-fifo-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-sns-fifonoattr-") + ".fifo";
        var topicArn = await CreateTopicNamed(ctx, name, "fifo-noattr", new() { ["FifoTopic"] = "true" });
        Ensure(IsArnOf(ctx, "sns", name, topicArn, "aws[a-z-]*"), $"TopicArn {Py.Repr(topicArn)} does not name the topic {Py.Repr(name)}");

        var got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest { Name = name }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Topic Name"),
            $"repeating CreateTopic of the FIFO topic with no attributes answered {Py.Repr(got)}");
        got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Attributes = new() { ["FifoTopic"] = "false" } }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Topic Name"),
            $"repeating CreateTopic of the FIFO topic with FifoTopic=false answered {Py.Repr(got)}");

        var fifo = (await TopicAttributes(ctx, topicArn)).GetValueOrDefault("FifoTopic");
        Ensure(fifo == "true", $"after the refused repeats the topic reads FifoTopic={Py.Repr(fifo)}");
        var again = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Attributes = new() { ["FifoTopic"] = "true" } })).TopicArn;
        Ensure(again == topicArn, $"the repeat naming FifoTopic=true returned {Py.Repr(again)}, not the topic");
        var seq = (await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = "still-fifo", MessageGroupId = "g", MessageDeduplicationId = "d1",
        })).SequenceNumber;
        Ensure(IsDigits(seq), $"a publish to the FIFO topic returned SequenceNumber {Py.Repr(seq)}; expected a decimal string");
    }
}
