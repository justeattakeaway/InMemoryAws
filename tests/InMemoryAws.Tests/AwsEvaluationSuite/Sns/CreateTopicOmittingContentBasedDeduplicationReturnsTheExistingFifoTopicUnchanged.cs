// Translated from behavioral/sns/check_create_topic_omitting_content_based_deduplication_returns_the_existing_fifo_topic_unchanged.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-topic-omitting-content-based-deduplication-returns-the-existing-fifo-topic-unchanged</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTopicOmittingContentBasedDeduplicationReturnsTheExistingFifoTopicUnchanged
{
    private const string Check = "create-topic-omitting-content-based-deduplication-returns-the-existing-fifo-topic-unchanged";

    /// <summary>
    /// A repeated CreateTopic that leaves ContentBasedDeduplication out is compared only on what it
    /// names: it returns the existing FIFO topic, which keeps deduplicating id-less publishes by body.
    /// </summary>
    [Test]
    [DisplayName("sns.create-topic-omitting-content-based-deduplication-returns-the-existing-fifo-topic-unchanged")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-cbd-omit-") + ".fifo";
        var arn = await CreateTopicNamed(ctx, name, Check, new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" });
        TopicPartition(ctx, arn, name);
        var again = await CreateTopicNamed(ctx, name, Check, new() { ["FifoTopic"] = "true" });
        Ensure(again == arn, $"CreateTopic without the attribute returned {Py.Repr(again)}, expected {Py.Repr(arn)}");
        var attrs = await TopicAttributes(ctx, arn);
        Ensure(attrs.GetValueOrDefault("ContentBasedDeduplication") == "true",
            $"the repeated CreateTopic reset ContentBasedDeduplication to {Py.Repr(attrs.GetValueOrDefault("ContentBasedDeduplication"))}");
        Ensure(attrs.GetValueOrDefault("FifoTopic") == "true", $"the topic reads FifoTopic={Py.Repr(attrs.GetValueOrDefault("FifoTopic"))}");
        var body = $"kept-{name}";
        var first = await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = body, MessageGroupId = "grp-o" });
        Ensure(!string.IsNullOrEmpty(first.SequenceNumber), $"an id-less publish was not sequenced: {PublishRepr(first)}");
        var repeat = await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = body, MessageGroupId = "grp-o" });
        Ensure(UuidMessageId(repeat) == UuidMessageId(first),
            $"a repeat of the same body got MessageId {Py.Repr(repeat.MessageId)}, not the first {Py.Repr(first.MessageId)}");
    }
}
