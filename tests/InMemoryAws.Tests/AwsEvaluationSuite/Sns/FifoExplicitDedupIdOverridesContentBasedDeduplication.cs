// Translated from behavioral/sns/check_fifo_explicit_dedup_id_overrides_content_based_deduplication.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-explicit-dedup-id-overrides-content-based-deduplication</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoExplicitDedupIdOverridesContentBasedDeduplication
{
    private const string Tag = "fifo-explicit-dedup-override";

    /// <summary>
    /// On a FIFO topic with content-based deduplication, an explicit MessageDeduplicationId wins:
    /// one body under two ids is delivered twice, and a new body under a used id is not delivered.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-explicit-dedup-id-overrides-content-based-deduplication")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var @base = FidelityContext.UniqueName("sim2real-snsdedupwin-");
        var topic = await CreateNamedFifoTopic(ctx, @base + ".fifo", Tag, contentBased: true);
        var (url, qarn) = await CreateNamedFifoQueue(ctx, @base + "-q.fifo", Tag, topic);
        await SubscribeConfirmed(ctx, topic, qarn, raw: true,
            state => $"queue subscription still PendingConfirmation={Py.Repr(state)} after 30 reads", timeoutS: 30);

        var firstId = @base + "-first";
        var secondId = @base + "-second";
        const string group = "prices";
        (string Body, string Dedup)[] sends =
        [
            ("same body", firstId),
            ("same body", secondId),
            ("other body", firstId),
        ];
        foreach (var (body, dedup) in sends)
        {
            var resp = await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic, Message = body, MessageGroupId = group, MessageDeduplicationId = dedup,
            });
            Ensure(!string.IsNullOrEmpty(resp.SequenceNumber),
                $"publish of {Py.Repr(body)} under its own dedup id returned no SequenceNumber: {PublishRepr(resp)}");
        }

        var closing = "closing " + @base;
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = closing, MessageGroupId = group, MessageDeduplicationId = @base + "-closing",
        });
        var delivered = await CollectUntil(ctx, url, closing, DedupIdOf);

        List<(string, string?)> expected = [("same body", firstId), ("same body", secondId)];
        Ensure(delivered.SequenceEqual(expected),
            "expected the identical body twice under its two explicit dedup ids and the reused id " +
            $"withheld; the queue got {Py.Repr(delivered)}");
    }
}
