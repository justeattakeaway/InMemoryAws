// Translated from behavioral/sqs/check_batch_entry_ids_differing_only_in_case_are_distinct_entries.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.batch-entry-ids-differing-only-in-case-are-distinct-entries</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchEntryIdsDifferingOnlyInCaseAreDistinctEntries
{
    private const string Check = "batch-entry-ids-differing-only-in-case-are-distinct-entries";
    private static readonly string[] Repeated = ["repeat-one", "repeat-two"];

    /// <summary>
    /// Batch entry Ids are compared case-sensitively: SendMessageBatch and DeleteMessageBatch accept
    /// Ids that differ only in case as separate entries, while an exact repeat refuses the batch.
    /// </summary>
    [Test]
    [DisplayName("sqs.batch-entry-ids-differing-only-in-case-are-distinct-entries")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-caseid-");
        var url = await Create(ctx, sqs, name, Check);
        var off = PublishedQueueUrlMismatch(ctx, url, name);
        Ensure(off is null, $"CreateQueue returned a QueueUrl not of the queue's form: {off}");

        // The exact repeat of one Id is refused as a whole; neither body is ever delivered.
        var refusal = await SqsFidelity.Refusal(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [new() { Id = "order", MessageBody = Repeated[0] }, new() { Id = "order", MessageBody = Repeated[1] }],
        }), "the batch was expected to be refused, but it succeeded");
        Ensure(refusal == ("AWS.SimpleQueueService.BatchEntryIdsNotDistinct", "Id order repeated."),
            $"an exact repeated Id answered {refusal}");

        (string Id, string Body)[] bodies = [("order", "lower-case-entry"), ("Order", "title-case-entry"), ("ORDER", "upper-case-entry")];
        var ids = bodies.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = bodies.Select(b => new SendMessageBatchRequestEntry { Id = b.Id, MessageBody = b.Body }).ToList(),
        });
        Ensure((sent.Failed ?? []).Count == 0, $"case-variant Ids had failed entries: {SqsFidelity.Repr((sent.Failed ?? []).Select(f => f.Id))}");
        var byId = new Dictionary<string, SendMessageBatchResultEntry>(StringComparer.Ordinal);
        foreach (var e in sent.Successful)
        {
            byId[e.Id] = e;
        }

        Ensure(ids.SetEquals(byId.Keys), $"Successful entries carry Ids {Sorted(byId.Keys)}, expected {Sorted(ids)}");
        foreach (var (entryId, body) in bodies)
        {
            var digest = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(body)));
            Ensure(byId[entryId].MD5OfMessageBody == digest,
                $"entry '{entryId}' reported body digest '{byId[entryId].MD5OfMessageBody}', its own body hashes to '{digest}'");
        }

        foreach (var (entryId, entry) in byId)
        {
            Ensure(FullMatch(Uuid, entry.MessageId), $"entry '{entryId}' reported a MessageId that is not a UUID: '{entry.MessageId}'");
        }

        var messageIds = byId.Values.Select(e => e.MessageId).ToHashSet();
        Ensure(messageIds.Count == bodies.Length, $"{bodies.Length} entries produced {messageIds.Count} distinct MessageIds");

        var got = await Collect(sqs, url, bodies.Select(b => b.Body).ToHashSet(), Budget(ctx, 10.0, 60.0, 30));
        foreach (var (entryId, body) in bodies)
        {
            Ensure(got[body].MessageId == byId[entryId].MessageId,
                $"body '{body}' arrived under a MessageId other than the one entry '{entryId}' reported");
            Ensure(IsHandle(got[body].ReceiptHandle),
                $"body '{body}' arrived with a ReceiptHandle that is not a string of 1 to 1024 characters");
        }

        var arrived = Repeated.Where(got.ContainsKey).ToList();
        Ensure(arrived.Count == 0, $"bodies {Sorted(arrived)} of the refused batch were delivered");

        // DeleteMessageBatch keys its result by the same case-sensitive Ids; the queue then empties,
        // so the refused batch left nothing behind either.
        var deleted = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = url, Entries = bodies.Select(b => new DeleteMessageBatchRequestEntry { Id = b.Id, ReceiptHandle = got[b.Body].ReceiptHandle }).ToList(),
        });
        Ensure((deleted.Failed ?? []).Count == 0, $"case-variant delete Ids failed: {SqsFidelity.Repr((deleted.Failed ?? []).Select(f => f.Id))}");
        Ensure(ids.SetEquals(deleted.Successful.Select(e => e.Id)),
            $"DeleteMessageBatch answered Ids {Sorted(deleted.Successful.Select(e => e.Id))}");

        var counts = await SqsFidelity.Counts(sqs, url);
        var clock = FidelityTime.StartNew();
        while (counts != ("0", "0"))
        {
            Ensure(clock.Elapsed.TotalSeconds < 60, $"queue still counts {counts} after the deletes");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            counts = await SqsFidelity.Counts(sqs, url);
        }
    }

    /// <summary>Receive until every body in <paramref name="wanted"/> has arrived once; body -> message.</summary>
    private static async Task<Dictionary<string, Message>> Collect(AmazonSQSClient sqs, string url, HashSet<string> wanted, double budgetS)
    {
        var got = new Dictionary<string, Message>();
        var clock = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(got.Keys))
        {
            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"bodies {Sorted(wanted.Except(got.Keys))} never arrived within {budgetS:0}s");
            }

            foreach (var m in await Receive(sqs, url, max: 10, wait: 2, visibility: 300))
            {
                got.TryAdd(m.Body, m);
            }
        }

        return got;
    }
}
