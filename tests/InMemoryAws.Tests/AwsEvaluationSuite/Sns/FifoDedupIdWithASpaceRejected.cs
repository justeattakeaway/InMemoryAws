// Translated from behavioral/sns/check_fifo_dedup_id_with_a_space_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-dedup-id-with-a-space-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoDedupIdWithASpaceRejected
{
    private const string Tag = "fifo-dedup-id-charset";

    // Every punctuation character the MessageDeduplicationId grammar admits, plus alphanumerics.
    private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

    /// <summary>
    /// A FIFO Publish whose MessageDeduplicationId holds a space is refused InvalidParameter and
    /// delivers nothing; the same id with the space replaced by punctuation is delivered under it.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-dedup-id-with-a-space-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var @base = FidelityContext.UniqueName("sim2real-snsdedupchr-");
        // A FIFO topic without content-based deduplication, so every publish names its own id.
        var topic = await CreateNamedFifoTopic(ctx, @base + ".fifo", Tag, contentBased: null);
        var (url, qarn) = await CreateNamedFifoQueue(ctx, @base + "-q.fifo", Tag, topic);
        await SubscribeConfirmed(ctx, topic, qarn, raw: true,
            state => $"queue subscription still PendingConfirmation={Py.Repr(state)} after 30 reads", timeoutS: 30);

        const string group = "ids";
        var legal = "Aa0" + Punctuation;
        var accepted = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = "legal id", MessageGroupId = group, MessageDeduplicationId = legal,
        });
        Ensure(!string.IsNullOrEmpty(accepted.SequenceNumber),
            "a dedup id of alphanumerics and every listed punctuation mark was not sequenced: " +
            PublishRepr(accepted));

        var spaced = "Aa0 " + Punctuation;
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = "spaced id", MessageGroupId = group, MessageDeduplicationId = spaced,
        }));
        (string?, string?) expected = ("InvalidParameter", "Invalid parameter: The MessageDeduplicationId parameter " +
            "can only include alphanumeric and punctuation characters. 1 to 128 in length");
        Ensure(got == expected, $"a dedup id containing a space gave {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var closing = "closing " + @base;
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = closing, MessageGroupId = group, MessageDeduplicationId = @base + "-closing",
        });
        var delivered = await CollectUntil(ctx, url, closing, DedupIdOf);
        List<(string, string?)> only = [("legal id", legal)];
        Ensure(delivered.SequenceEqual(only),
            $"only the legal-id publish may reach the queue, under its own id; got {Py.Repr(delivered)}");
    }
}
