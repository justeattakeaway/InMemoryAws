// Translated from behavioral/sns/check_fifo_content_based_dedup_ignores_message_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-content-based-dedup-ignores-message-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoContentBasedDedupIgnoresMessageAttributes
{
    private const string Tag = "fifo-content-dedup-attrs";

    /// <summary>
    /// Content-based deduplication hashes the body only: a FIFO publish repeating a body with
    /// different message attributes is withheld, while a new body with those attributes is delivered.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-content-based-dedup-ignores-message-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var @base = FidelityContext.UniqueName("sim2real-snsdedupattr-");
        var topic = await CreateNamedFifoTopic(ctx, @base + ".fifo", Tag, contentBased: true);
        var (url, qarn) = await CreateNamedFifoQueue(ctx, @base + "-q.fifo", Tag, topic);
        await SubscribeConfirmed(ctx, topic, qarn, raw: true,
            state => $"queue subscription still PendingConfirmation={Py.Repr(state)} after 30 reads", timeoutS: 30);

        const string group = "catalog";
        var body = "price update " + @base;
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body, MessageGroupId = group, MessageAttributes = Attr("wholesale") });
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body, MessageGroupId = group, MessageAttributes = Attr("retail") });
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body + " retail", MessageGroupId = group, MessageAttributes = Attr("retail") });

        var closing = "closing " + @base;
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = closing, MessageGroupId = group });
        var delivered = await CollectUntil(ctx, url, closing,
            m => m.MessageAttributes?.GetValueOrDefault("tier")?.StringValue, messageAttributes: true);

        List<(string, string?)> expected = [(body, "wholesale"), (body + " retail", "retail")];
        Ensure(delivered.SequenceEqual(expected),
            "expected the repeated body withheld despite its new attributes and the new body " +
            $"delivered; the queue got {Py.Repr(delivered)}");
    }

    private static Dictionary<string, SnsMessageAttributeValue> Attr(string value) =>
        new() { ["tier"] = new SnsMessageAttributeValue { DataType = "String", StringValue = value } };
}
