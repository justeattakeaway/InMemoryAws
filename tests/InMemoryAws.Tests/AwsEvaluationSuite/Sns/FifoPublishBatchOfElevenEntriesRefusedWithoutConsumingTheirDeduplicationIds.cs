// Translated from behavioral/sns/check_fifo_publish_batch_of_eleven_entries_refused_without_consuming_their_deduplication_ids.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-publish-batch-of-eleven-entries-refused-without-consuming-their-deduplication-ids</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoPublishBatchOfElevenEntriesRefusedWithoutConsumingTheirDeduplicationIds
{
    private const string Label = "sns-fifo-batch-count-dedup";

    /// <summary>
    /// A FIFO topic refuses an 11-entry PublishBatch whole and stores none of it, so a 10-entry batch
    /// reusing the first ten deduplication ids is accepted in full and only its bodies arrive, in order.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-publish-batch-of-eleven-entries-refused-without-consuming-their-deduplication-ids")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateNamedFifoTopic(ctx, FidelityContext.UniqueName("sim2real-fifo-batch-") + ".fifo", Label, contentBased: false);
        var queueUrl = await FifoQueueSubscribed(ctx, topicArn);

        var runTag = FidelityContext.UniqueName("b");
        var dedupIds = Enumerable.Range(0, 11).Select(i => $"{runTag}-d{i}").ToList();

        List<PublishBatchRequestEntry> Entries(string prefix, int count) =>
            Enumerable.Range(0, count).Select(i => new PublishBatchRequestEntry
            {
                Id = $"{prefix}{i}", Message = $"{prefix}-body-{i}", MessageGroupId = "g1", MessageDeduplicationId = dedupIds[i],
            }).ToList();

        var (code, message) = await Refusal(() => sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn, PublishBatchRequestEntries = Entries("refused", 11),
        }));
        const string expected = "The batch request contains more entries than permissible.";
        Ensure((code, message) == ("TooManyEntriesInBatchRequest", expected),
            $"an 11-entry FIFO batch must be refused with TooManyEntriesInBatchRequest {Py.Repr(expected)}, " +
            $"got {Py.Repr(code)} {Py.Repr(message)}");

        var resp = await sns.PublishBatchAsync(new PublishBatchRequest { TopicArn = topicArn, PublishBatchRequestEntries = Entries("kept", 10) });
        var successful = resp.Successful ?? [];
        var okIds = successful.Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        var seqOk = successful.All(e => IsDigits(e.SequenceNumber ?? ""));
        var failed = Rows(resp.Failed);
        var wantIds = Enumerable.Range(0, 10).Select(i => $"kept{i}").Order(StringComparer.Ordinal).ToList();
        Ensure(okIds.SequenceEqual(wantIds) && failed.Count == 0 && seqOk,
            "every entry of a 10-entry FIFO batch must succeed with a numeric SequenceNumber; got " +
            $"successful ids {Py.Repr(okIds)}, failed {(resp.Failed is null ? "None" : Py.Repr(failed))}, numeric sequence {Py.Repr(seqOk)}");

        var started = FidelityTime.StartNew();
        var bodies = await ReceiveCount(ctx, queueUrl, 10, budgetS: 120.0);
        var latency = started.Elapsed.TotalSeconds;
        bodies.AddRange(await CollectFor(ctx, queueUrl, Math.Max(10.0, 3 * latency)));
        Ensure(bodies.SequenceEqual(Enumerable.Range(0, 10).Select(i => $"kept-body-{i}")),
            "the queue must receive the ten accepted bodies in entry order and nothing of the refused " +
            $"batch; got {Py.Repr(bodies)}");
    }

    /// <summary>A FIFO queue that accepts only this topic, subscribed raw and polled until confirmed.</summary>
    private static async Task<string> FifoQueueSubscribed(FidelityContext ctx, string topicArn)
    {
        var (url, queueArn) = await CreateNamedFifoQueue(ctx, FidelityContext.UniqueName("sim2real-fifo-batch-q-") + ".fifo", Label, topicArn);
        await SubscribeConfirmed(ctx, topicArn, queueArn, raw: true,
            state => $"subscription still PendingConfirmation={Py.Repr(state)}");
        return url;
    }

    /// <summary>One long poll; each message is deleted on receipt so the group can advance.</summary>
    private static async Task<List<string>> Bodies(FidelityContext ctx, string url, int waitS)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = waitS }))
            .Messages ?? [];
        foreach (var m in msgs)
        {
            await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
        }

        return msgs.Select(m => m.Body).ToList();
    }

    private static async Task<List<string>> ReceiveCount(FidelityContext ctx, string url, int count, double budgetS)
    {
        var deadline = FidelityTime.StartNew();
        var got = new List<string>();
        while (got.Count < count)
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"only {Py.Repr(got)} arrived within {budgetS}s; expected {count}");
            }

            got.AddRange(await Bodies(ctx, url, 5));
        }

        return got;
    }

    /// <summary>Every body the queue yields over the whole window, so a late arrival is quoted.</summary>
    private static async Task<List<string>> CollectFor(FidelityContext ctx, string url, double windowS)
    {
        var deadline = FidelityTime.StartNew();
        var seen = new List<string>();
        while (deadline.Elapsed < TimeSpan.FromSeconds(windowS))
        {
            seen.AddRange(await Bodies(ctx, url, 2));
        }

        return seen;
    }
}
