// Translated from behavioral/sns/check_create_topic_content_based_deduplication_value_other_than_true_or_false_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-topic-content-based-deduplication-value-other-than-true-or-false-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTopicContentBasedDeduplicationValueOtherThanTrueOrFalseRejected
{
    private const string Check = "create-topic-content-based-deduplication-value-other-than-true-or-false-rejected";

    private const string Bad = "yes";

    /// <summary>
    /// CreateTopic of a FIFO topic with ContentBasedDeduplication set to a word other than true or
    /// false is refused with InvalidParameter and creates nothing; the same name with true succeeds.
    /// </summary>
    [Test]
    [DisplayName("sns.create-topic-content-based-deduplication-value-other-than-true-or-false-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-cbd-val-") + ".fifo";
        var probeName = FidelityContext.UniqueName("sim2real-cbd-ref-") + ".fifo";
        var probeArn = await CreateTopicNamed(ctx, probeName, Check, new() { ["FifoTopic"] = "true" });
        var partition = TopicPartition(ctx, probeArn, probeName);
        var arn = $"arn:{partition}:sns:{ctx.Region}:{ctx.Account}:{name}";

        // Registered before the refused call so an unexpected success cannot leak the topic.
        DeleteTopicAtEnd(ctx, arn);
        var got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = Bad },
            Tags = [new() { Key = "sim2real", Value = Check }],
        }));
        var want = ("InvalidParameter", $"Invalid parameter: Attributes Reason: ContentBasedDeduplication: Invalid value [{Bad}]. Must be true or false.");
        Ensure(got == want, $"refusal was {Py.Repr(got)}, expected {Py.Repr(want)}");
        var absent = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn }));
        Ensure(absent == ("NotFound", "Topic does not exist"), $"reading the refused topic gave {Py.Repr(absent)}; it must not exist");
        var made = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        TopicPartition(ctx, made, name);
        Ensure(made == arn, $"the accepted CreateTopic returned {Py.Repr(made)}, expected {Py.Repr(arn)}");
        var stored = (await TopicAttributes(ctx, made)).GetValueOrDefault("ContentBasedDeduplication");
        Ensure(stored == "true", $"the accepted topic reads ContentBasedDeduplication={Py.Repr(stored)}");
    }
}
