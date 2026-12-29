// Translated from behavioral/sqs/check_fifo_message_id_is_assigned_per_accepted_message_and_reaches_the_consumer.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Numerics;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-message-id-is-assigned-per-accepted-message-and-reaches-the-consumer</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoMessageIdIsAssignedPerAcceptedMessageAndReachesTheConsumer
{
    private const string Check = "fifo-message-id-is-assigned-per-accepted-message-and-reaches-the-consumer";
    private const string GroupId = "ledger";

    /// <summary>
    /// A FIFO queue mints its own MessageId for every accepted send, single or batched, distinct
    /// from the caller's deduplication and entry ids; the consumer receives each message under that id
    /// and SequenceNumber, in send order, and a new deduplication id for the same body gets a new id.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-queue-message-identifiers.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-message-id-is-assigned-per-accepted-message-and-reaches-the-consumer")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifoid-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "60" });
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal), $"queue URL has an unexpected form: '{url}'");

        var runId = Guid.NewGuid().ToString("N")[..8];
        List<(string Body, string Dedup, string Id, string Seq)> sent = []; // in send order
        for (var i = 0; i < 3; i++)
        {
            var (body, dedup) = ($"entry-{i}-{runId}", Guid.NewGuid().ToString());
            var r = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = body, MessageGroupId = GroupId, MessageDeduplicationId = dedup,
            });
            sent.Add((body, dedup, r.MessageId, r.SequenceNumber));
        }

        (string Entry, string Dedup)[] batchDedups = [("first", Guid.NewGuid().ToString()), ("second", Guid.NewGuid().ToString())];
        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = batchDedups.Select(b => new SendMessageBatchRequestEntry
            {
                Id = b.Entry, MessageBody = $"batch-{b.Entry}-{runId}", MessageGroupId = GroupId, MessageDeduplicationId = b.Dedup,
            }).ToList(),
        });
        Ensure((batch.Failed ?? []).Count == 0, $"the FIFO batch had failed entries: {SqsFidelity.Repr((batch.Failed ?? []).Select(f => f.Id))}");
        var byEntry = (batch.Successful ?? []).ToDictionary(e => e.Id);
        Ensure(byEntry.Keys.Order(StringComparer.Ordinal).SequenceEqual(["first", "second"]), $"batch Successful ids were {Sorted(byEntry.Keys)}");
        foreach (var (entry, dedup) in batchDedups)
        {
            sent.Add(($"batch-{entry}-{runId}", dedup, byEntry[entry].MessageId, byEntry[entry].SequenceNumber));
        }

        foreach (var s in sent)
        {
            Ensure(FullMatch(Uuid, s.Id), $"{s.Body}: MessageId '{s.Id}' is not a lower-case UUID");
            Ensure(s.Id != s.Dedup, $"{s.Body}: MessageId echoes the deduplication id '{s.Dedup}'");
            Ensure(FullMatch("[0-9]+", s.Seq), $"{s.Body}: SequenceNumber '{s.Seq}' is not a digit string");
        }

        var ids = sent.Select(s => s.Id).ToList();
        Ensure(ids.Distinct().Count() == ids.Count, $"MessageIds repeat across distinct sends: {SqsFidelity.Repr(ids)}");
        Ensure(!ids.Intersect(batchDedups.Select(b => b.Entry)).Any(), $"a batch MessageId equals a caller entry id: {SqsFidelity.Repr(ids)}");
        var seqs = sent.Select(s => Number(s.Seq)).ToList();
        Ensure(seqs.SequenceEqual(seqs.Order()) && seqs.Distinct().Count() == seqs.Count,
            $"SequenceNumbers within one group do not increase in send order: {Py.Repr(seqs)}");

        var budget = Budget(ctx, 20.0, 90.0, 60);
        var received = await Consume(sqs, url, sent.Count, budget);
        var got = received.Select(m => (m.Body, m.MessageId, m.Attributes.GetValueOrDefault("SequenceNumber"),
            m.Attributes.GetValueOrDefault("MessageDeduplicationId"), m.Attributes.GetValueOrDefault("MessageGroupId"))).ToList();
        var want = sent.Select(s => (s.Body, s.Id, (string?)s.Seq, (string?)s.Dedup, (string?)GroupId)).ToList();
        Ensure(got.SequenceEqual(want), $"the consumer received {Py.Repr(got)}; expected, in send order, {Py.Repr(want)}");

        // Same body, fresh deduplication id: a new message, so a new id.
        var againDedup = Guid.NewGuid().ToString();
        var again = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = sent[0].Body, MessageGroupId = GroupId, MessageDeduplicationId = againDedup,
        });
        var againId = again.MessageId;
        Ensure(FullMatch(Uuid, againId), $"resend MessageId '{againId}' is not a UUID");
        Ensure(!ids.Contains(againId),
            $"a resend of '{sent[0].Body}' under a new deduplication id reused an earlier MessageId '{againId}'");
        Ensure(Number(again.SequenceNumber) > seqs[^1],
            $"the resend's SequenceNumber '{again.SequenceNumber}' does not follow {seqs[^1]}");
        var resent = await Consume(sqs, url, 1, budget);
        Ensure(resent.Count == 1, $"the resend arrived among {resent.Count} messages");
        Ensure((resent[0].Body, resent[0].MessageId) == (sent[0].Body, againId),
            $"the resend arrived as {(resent[0].Body, resent[0].MessageId)}, expected {(sent[0].Body, againId)}");
    }

    private static BigInteger Number(string digits) => BigInteger.Parse(digits, CultureInfo.InvariantCulture);

    /// <summary>The first <paramref name="count"/> distinct messages in delivery order, each deleted after it is read.</summary>
    private static async Task<List<Message>> Consume(AmazonSQSClient sqs, string url, int count, double budgetS)
    {
        List<Message> got = [];
        var clock = FidelityTime.StartNew();
        while (got.Count < count)
        {
            foreach (var m in await Receive(sqs, url, max: 10, wait: 2, system: ["SequenceNumber", "MessageDeduplicationId", "MessageGroupId"]))
            {
                if (got.TrueForAll(g => g.MessageId != m.MessageId))
                {
                    got.Add(m);
                }

                await Delete(sqs, url, m);
            }

            if (got.Count < count && clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"only {got.Count} of {count} messages arrived within {budgetS}s");
            }
        }

        return got;
    }
}
