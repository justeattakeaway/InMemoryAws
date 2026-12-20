// Translated from behavioral/sns/check_fifo_content_based_dedup_id_is_the_sha256_of_the_body.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-content-based-dedup-id-is-the-sha256-of-the-body</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoContentBasedDedupIdIsTheSha256OfTheBody
{
    private const string Tag = "fifo-content-dedup-sha256";

    /// <summary>
    /// A content-deduplicated FIFO publish is delivered under the SHA-256 hex digest of its body,
    /// and a later publish naming that digest as its MessageDeduplicationId is a duplicate.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-content-based-dedup-id-is-the-sha256-of-the-body")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var @base = FidelityContext.UniqueName("sim2real-snsdedupsha-");
        var topic = await CreateNamedFifoTopic(ctx, @base + ".fifo", Tag, contentBased: true);
        var (url, qarn) = await CreateNamedFifoQueue(ctx, @base + "-q.fifo", Tag, topic);
        await SubscribeConfirmed(ctx, topic, qarn, raw: true,
            state => $"queue subscription still PendingConfirmation={Py.Repr(state)} after 30 reads", timeoutS: 30);

        const string group = "orders";
        var hashedBody = "order " + @base + " placed";
        var digest = Sha256Hex(hashedBody);
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = hashedBody, MessageGroupId = group });
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = "reuses the digest", MessageGroupId = group, MessageDeduplicationId = digest,
        });
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = "fresh id", MessageGroupId = group, MessageDeduplicationId = @base + "-fresh",
        });

        var closing = "closing " + @base;
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = closing, MessageGroupId = group, MessageDeduplicationId = @base + "-closing",
        });
        var delivered = await CollectUntil(ctx, url, closing, DedupIdOf);

        List<(string, string?)> expected = [(hashedBody, digest), ("fresh id", @base + "-fresh")];
        Ensure(delivered.SequenceEqual(expected),
            $"expected the body under its SHA-256 digest {Py.Repr(digest)}, the digest reuse withheld and " +
            $"the fresh id delivered; the queue got {Py.Repr(delivered)}");
    }
}
