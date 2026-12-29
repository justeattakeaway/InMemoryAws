// Translated from behavioral/sns/check_content_based_deduplication_on_a_standard_topic_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.content-based-deduplication-on-a-standard-topic-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ContentBasedDeduplicationOnAStandardTopicRejected
{
    private const string Check = "content-based-deduplication-on-a-standard-topic-rejected";

    /// <summary>
    /// ContentBasedDeduplication belongs to FIFO topics: a standard CreateTopic carrying it is refused
    /// and creates nothing, SetTopicAttributes on a standard topic is refused, and a FIFO topic takes it.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_SetTopicAttributes.html
    /// </summary>
    [Test]
    [DisplayName("sns.content-based-deduplication-on-a-standard-topic-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var stdName = FidelityContext.UniqueName("sim2real-behav-sns-cbdstd-s-");
        var standard = await CreateTopicNamed(ctx, stdName, Check);
        Ensure(IsArnOf(ctx, "sns", stdName, standard), $"CreateTopic returned {Py.Repr(standard)}");

        var refusedName = FidelityContext.UniqueName("sim2real-behav-sns-cbdstd-r-");
        var refusedArn = $"arn:{standard.Split(':')[1]}:sns:{ctx.Region}:{ctx.Account}:{refusedName}";

        // Registered before the refused call so an over-permissive create is still cleaned up.
        DeleteTopicAtEnd(ctx, refusedArn);
        var got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = refusedName, Attributes = new() { ["ContentBasedDeduplication"] = "true" }, Tags = [new() { Key = "sim2real", Value = Check }],
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: Unknown attribute ContentBasedDeduplication"),
            $"a standard CreateTopic with ContentBasedDeduplication gave {Py.Repr(got)}");
        var absent = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = refusedArn }));
        Ensure(absent == ("NotFound", "Topic does not exist"),
            $"after the refused create, GetTopicAttributes on its ARN gave {Py.Repr(absent)}");

        got = await Refusal(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = standard, AttributeName = "ContentBasedDeduplication", AttributeValue = "true",
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: AttributeName"),
            $"SetTopicAttributes ContentBasedDeduplication on a standard topic gave {Py.Repr(got)}");
        var stdAttrs = await TopicAttributes(ctx, standard);
        Ensure(!stdAttrs.ContainsKey("ContentBasedDeduplication"),
            $"the standard topic now reports ContentBasedDeduplication={Py.Repr(stdAttrs.GetValueOrDefault("ContentBasedDeduplication"))}");

        var fifoName = FidelityContext.UniqueName("sim2real-behav-sns-cbdstd-f-") + ".fifo";
        var fifo = await CreateTopicNamed(ctx, fifoName, Check, new() { ["FifoTopic"] = "true" });
        Ensure(IsArnOf(ctx, "sns", fifoName, fifo), $"CreateTopic returned {Py.Repr(fifo)}");
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = fifo, AttributeName = "ContentBasedDeduplication", AttributeValue = "true",
        });
        var fifoAttrs = await TopicAttributes(ctx, fifo);
        Ensure(fifoAttrs.GetValueOrDefault("ContentBasedDeduplication") == "true",
            $"the FIFO topic reports ContentBasedDeduplication={Py.Repr(fifoAttrs.GetValueOrDefault("ContentBasedDeduplication"))}");
    }
}
