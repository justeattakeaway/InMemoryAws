// Translated from behavioral/sns/check_recreating_a_fifo_topic_with_another_content_based_deduplication_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.recreating-a-fifo-topic-with-another-content-based-deduplication-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecreatingAFifoTopicWithAnotherContentBasedDeduplicationRejected
{
    private const string Check = "recreating-a-fifo-topic-with-another-content-based-deduplication-rejected";

    private const string NeedsDedup =
        "Invalid parameter: The topic should either have ContentBasedDeduplication enabled or MessageDeduplicationId provided explicitly";

    /// <summary>
    /// CreateTopic on an existing FIFO name returns its ARN for the attributes it holds but refuses
    /// another ContentBasedDeduplication, which Publish shows unchanged until SetTopicAttributes moves it.
    /// </summary>
    [Test]
    [DisplayName("sns.recreating-a-fifo-topic-with-another-content-based-deduplication-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-behav-sns-cbdre-") + ".fifo";
        var arn = await CreateTopicNamed(ctx, name, Check, Attributes("false"));
        Ensure(IsArnOf(ctx, "sns", name, arn), $"CreateTopic returned {Py.Repr(arn)}");
        var again = await CreateTopicNamed(ctx, name, attributes: Attributes("false"));
        Ensure(again == arn, "CreateTopic with the held attributes returned a different ARN");

        var got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Attributes = Attributes("true") }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: Topic already exists with different attributes"),
            $"CreateTopic with another ContentBasedDeduplication gave {Py.Repr(got)}");
        var cbd = (await TopicAttributes(ctx, arn)).GetValueOrDefault("ContentBasedDeduplication");
        Ensure(cbd == "false", $"the refused create moved ContentBasedDeduplication to {Py.Repr(cbd)}");
        got = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = "body-a", MessageGroupId = "g1" }), PublishRepr);
        Ensure(got == ("InvalidParameter", NeedsDedup), $"a publish without a deduplication id gave {Py.Repr(got)}");
        var sent = await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = "body-a", MessageGroupId = "g1", MessageDeduplicationId = "d1" });
        Ensure(!string.IsNullOrEmpty(sent.MessageId) && IsDigits(sent.SequenceNumber),
            $"a publish with a deduplication id returned {PublishRepr(sent)}");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = arn, AttributeName = "ContentBasedDeduplication", AttributeValue = "true",
        });
        var now = await CreateTopicNamed(ctx, name, attributes: Attributes("true"));
        Ensure(now == arn, "after SetTopicAttributes, CreateTopic with the new attributes returned another ARN");
        var implicitId = await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = "body-b", MessageGroupId = "g1" });
        Ensure(!string.IsNullOrEmpty(implicitId.MessageId) && IsDigits(implicitId.SequenceNumber),
            $"a publish relying on content-based deduplication returned {PublishRepr(implicitId)}");
        Ensure(Sequence(implicitId) > Sequence(sent),
            $"sequence {Py.Repr(implicitId.SequenceNumber)} does not follow {Py.Repr(sent.SequenceNumber)} in the group");
    }

    private static Dictionary<string, string> Attributes(string contentBased) =>
        new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = contentBased };

    private static System.Numerics.BigInteger Sequence(PublishResponse response) =>
        System.Numerics.BigInteger.Parse(response.SequenceNumber, CultureInfo.InvariantCulture);
}
