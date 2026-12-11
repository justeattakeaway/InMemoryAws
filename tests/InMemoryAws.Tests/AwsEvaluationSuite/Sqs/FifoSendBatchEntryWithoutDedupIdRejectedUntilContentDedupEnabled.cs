// Translated from behavioral/sqs/check_fifo_send_batch_entry_without_dedup_id_rejected_until_content_dedup_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-send-batch-entry-without-dedup-id-rejected-until-content-dedup-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoSendBatchEntryWithoutDedupIdRejectedUntilContentDedupEnabled
{
    private const string Check = "fifo-send-batch-entry-without-dedup-id-rejected-until-content-dedup-enabled";

    /// <summary>
    /// A FIFO batch entry with no MessageDeduplicationId is refused while the queue lacks content-based
    /// deduplication, sending none of its siblings; once it is enabled, the identical batch is sent.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/using-messagededuplicationid-property.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-send-batch-entry-without-dedup-id-rejected-until-content-dedup-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-batchdedup-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "false" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => DropQueue(sqs, url));

        // Control: with every entry carrying an id, the batch is sent whole.
        var withIds = Enumerable.Range(0, 3).Select(i => new SendMessageBatchRequestEntry
        {
            Id = $"e{i}", MessageBody = $"invoice-{i}", MessageGroupId = "ledger", MessageDeduplicationId = $"invoice-{i}",
        }).ToList();
        var sent = await BatchOutcome(sqs, url, withIds);
        Ensure(sent == "('sent', ['e0', 'e1', 'e2'], [])", $"a batch with every dedup id gave {sent}");
        var first = await Drain(sqs, url, 3);
        Ensure(first.SequenceEqual(["invoice-0", "invoice-1", "invoice-2"]), $"the control batch was received as [{string.Join(", ", first)}]");

        // Break one thing: the middle entry carries no id.
        List<SendMessageBatchRequestEntry> Broken() =>
        [
            new() { Id = "e0", MessageBody = "receipt-0", MessageGroupId = "ledger", MessageDeduplicationId = "receipt-0" },
            new() { Id = "e1", MessageBody = "receipt-1", MessageGroupId = "ledger" },
            new() { Id = "e2", MessageBody = "receipt-2", MessageGroupId = "ledger", MessageDeduplicationId = "receipt-2" },
        ];
        var got = await BatchOutcome(sqs, url, Broken());
        Ensure(got == "('refused', 'InvalidParameterValue', " +
            "'The queue should either have ContentBasedDeduplication enabled or MessageDeduplicationId provided explicitly')",
            $"a batch with an entry lacking a dedup id gave {got}");

        // Effect absent: neither sibling of the refused entry was enqueued.
        var leaked = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 3 })).Messages ?? [];
        Ensure(leaked.Count == 0, $"the refused batch enqueued [{string.Join(", ", leaked.Select(m => m.Body))}]");
        var empty = new Dictionary<string, string> { ["ApproximateNumberOfMessages"] = "0", ["ApproximateNumberOfMessagesNotVisible"] = "0" };
        var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. empty.Keys.Order(StringComparer.Ordinal)] })).Attributes ?? [];
        Ensure(counts.Count == empty.Count && empty.All(kv => counts.GetValueOrDefault(kv.Key) == kv.Value),
            $"after the refused batch the queue reports {{{string.Join(", ", counts)}}}");

        // Restore: enabling content-based deduplication makes the identical batch acceptable.
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["ContentBasedDeduplication"] = "true" } });
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ContentBasedDeduplication"] })).Attributes ?? [];
            if (attrs.Count == 1 && attrs.GetValueOrDefault("ContentBasedDeduplication") == "true")
            {
                break;
            }

            Ensure(deadline.Elapsed.TotalSeconds < 60, $"ContentBasedDeduplication read back {{{string.Join(", ", attrs)}}}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var again = await BatchOutcome(sqs, url, Broken());
        Ensure(again == "('sent', ['e0', 'e1', 'e2'], [])", $"the same batch under content dedup gave {again}");
        var later = await Drain(sqs, url, 3);
        Ensure(later.SequenceEqual(["receipt-0", "receipt-1", "receipt-2"]), $"the restored batch was received as [{string.Join(", ", later)}]");
        var extra = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 3 })).Messages ?? [];
        Ensure(extra.Count == 0, $"beyond the restored batch the queue held [{string.Join(", ", extra.Select(m => m.Body))}]");
    }

    private static async Task DropQueue(AmazonSQSClient sqs, string url)
    {
        var error = await FidelityContext.CaptureError(() => sqs.DeleteQueueAsync(url));
        if (error is not null && error.Code != "AWS.SimpleQueueService.NonExistentQueue")
        {
            throw error.Exception;
        }
    }

    /// <summary>
    /// <c>('refused', code, message)</c> for a refused request, else <c>('sent', ok_ids, failed)</c>,
    /// in the Python tuple's repr.
    /// </summary>
    private static async Task<string> BatchOutcome(AmazonSQSClient sqs, string url, List<SendMessageBatchRequestEntry> entries)
    {
        var (resp, error) = await FidelityContext.Capture(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries }));
        if (error is not null)
        {
            return $"('refused', '{error.Code}', '{error.Message}')";
        }

        var failed = (resp!.Failed ?? []).Select(f => $"('{f.Id}', '{f.Code}', '{f.Message}')").Order(StringComparer.Ordinal);
        var ok = (resp.Successful ?? []).Select(s => $"'{s.Id}'").Order(StringComparer.Ordinal);
        return $"('sent', [{string.Join(", ", ok)}], [{string.Join(", ", failed)}])";
    }

    /// <summary>Receive and delete until <paramref name="want"/> bodies are held; returns them in receive order.</summary>
    private static async Task<List<string>> Drain(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
    {
        List<string> bodies = [];
        var deadline = FidelityTime.StartNew();
        while (bodies.Count < want)
        {
            Ensure(deadline.Elapsed.TotalSeconds < budgetS, $"received only [{string.Join(", ", bodies)}] of {want} within {budgetS} s");
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return bodies;
    }
}
