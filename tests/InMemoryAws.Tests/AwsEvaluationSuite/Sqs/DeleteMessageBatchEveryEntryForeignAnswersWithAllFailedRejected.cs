// Translated from behavioral/sqs/check_delete_message_batch_every_entry_foreign_answers_with_all_failed_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delete-message-batch-every-entry-foreign-answers-with-all-failed-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteMessageBatchEveryEntryForeignAnswersWithAllFailedRejected
{
    private const string Check = "delete-message-batch-every-entry-foreign-answers-with-all-failed-rejected";

    /// <summary>
    /// A DeleteMessageBatch whose every receipt handle belongs to another queue still answers,
    /// with Successful empty and each entry in Failed under its own Id naming its own handle,
    /// and deletes nothing; the same entries sent to their own queue then delete every message.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_DeleteMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.delete-message-batch-every-entry-foreign-answers-with-all-failed-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var home = await MakeQueue(ctx, sqs, "home");
        var elsewhere = await MakeQueue(ctx, sqs, "else");

        var bodies = new HashSet<string> { "ledger-entry-north", "ledger-entry-south", "ledger-entry-east" };
        foreach (var body in bodies.Order(StringComparer.Ordinal))
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = home, MessageBody = body });
        }

        var handles = await Collect(ctx, sqs, home, bodies, hideS: 3);

        var ids = new Dictionary<string, string> { ["north"] = "ledger-entry-north", ["south"] = "ledger-entry-south", ["east"] = "ledger-entry-east" };
        var entries = ids.Select(kv => new DeleteMessageBatchRequestEntry { Id = kv.Key, ReceiptHandle = handles[kv.Value] }).ToList();
        var resp = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest { QueueUrl = elsewhere, Entries = entries });

        // AWS leaves Successful out of the answer when no entry succeeded.
        Ensure(resp.Successful is null or { Count: 0 },
            $"no entry names a message of the addressed queue, yet Successful is [{string.Join(", ", (resp.Successful ?? []).Select(s => s.Id))}]");
        var failedRows = resp.Failed ?? [];
        var failed = failedRows.ToDictionary(f => f.Id);
        Ensure(failed.Keys.ToHashSet().SetEquals(ids.Keys),
            $"Failed Ids [{string.Join(", ", failed.Keys.Order(StringComparer.Ordinal))}], expected [{string.Join(", ", ids.Keys.Order(StringComparer.Ordinal))}]");
        Ensure(failedRows.Count == entries.Count, $"Failed has {failedRows.Count} rows for 3 entries");
        foreach (var (eid, body) in ids)
        {
            var row = failed[eid];
            var got = (row.Code, row.Message, row.SenderFault);
            var want = ("ReceiptHandleIsInvalid", $"The receipt handle \"{handles[body]}\" is not valid for this queue.", (bool?)true);
            Ensure(got == want, $"entry '{eid}': Failed row {got}, expected {want}");
        }

        // Every message survives the refused batch: each comes back once its visibility lapses.
        var fresh = await Collect(ctx, sqs, home, bodies, hideS: 60);
        Ensure(fresh.Keys.ToHashSet().SetEquals(bodies),
            $"after the refused batch the queue held [{string.Join(", ", fresh.Keys.Order(StringComparer.Ordinal))}]");

        var control = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = home,
            Entries = ids.Select(kv => new DeleteMessageBatchRequestEntry { Id = kv.Key, ReceiptHandle = fresh[kv.Value] }).ToList(),
        });
        // AWS leaves Failed out of the answer when every entry succeeded.
        Ensure(control.Failed is null or { Count: 0 },
            $"deleting from the owning queue failed: [{string.Join(", ", (control.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        var ok = (control.Successful ?? []).Select(s => s.Id).ToHashSet();
        Ensure(ok.SetEquals(ids.Keys),
            $"the owning queue deleted Ids [{string.Join(", ", ok.Order(StringComparer.Ordinal))}], expected [{string.Join(", ", ids.Keys.Order(StringComparer.Ordinal))}]");

        List<string> attrs = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        var budget = BudgetSeconds(ctx, 90.0, 20);
        while (true)
        {
            var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = home, AttributeNames = attrs })).Attributes!;
            if (attrs.All(a => counts[a] == "0"))
            {
                break;
            }

            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"the queue never emptied after the control delete: {{{string.Join(", ", counts)}}}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>A wait bounded by cap_s and by the runner's remaining time less reserve_s, at least 1 s.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capSeconds, double reserveSeconds = 0.0) =>
        Math.Max(1.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - reserveSeconds));

    private static async Task<string> MakeQueue(FidelityContext ctx, AmazonSQSClient sqs, string label)
    {
        var name = FidelityContext.UniqueName($"sim2real-dmb-{label}-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        return url;
    }

    /// <summary>Receive until every body in ``bodies`` has been seen; map body -> latest receipt handle.</summary>
    private static async Task<Dictionary<string, string>> Collect(FidelityContext ctx, AmazonSQSClient sqs, string url, HashSet<string> bodies, int hideS)
    {
        var seen = new Dictionary<string, string>();
        var deadline = FidelityTime.StartNew();
        var budget = BudgetSeconds(ctx, 90.0, 30);
        while (!bodies.IsSubsetOf(seen.Keys))
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"saw only [{string.Join(", ", seen.Keys.Order(StringComparer.Ordinal))}] of [{string.Join(", ", bodies.Order(StringComparer.Ordinal))}] on the queue");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = hideS,
            })).Messages ?? [])
            {
                seen[m.Body] = m.ReceiptHandle;
            }
        }

        return seen;
    }
}
