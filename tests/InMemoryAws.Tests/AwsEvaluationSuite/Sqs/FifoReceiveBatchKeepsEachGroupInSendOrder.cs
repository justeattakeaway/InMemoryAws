// Translated from behavioral/sqs/check_fifo_receive_batch_keeps_each_group_in_send_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Numerics;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-batch-keeps-each-group-in-send-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoReceiveBatchKeepsEachGroupInSendOrder
{
    private const string Check = "fifo-receive-batch-keeps-each-group-in-send-order";
    private const int PerGroup = 5;
    private static readonly string[] Groups = ["amber", "cobalt"];

    /// <summary>
    /// Every ReceiveMessage batch from a FIFO queue lists each message group's messages as the next
    /// unseen run of that group's send order, at least one batch returns several messages of one group,
    /// and each group's sequence numbers, the ones SendMessage returned, rise strictly across the drain.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-batch-keeps-each-group-in-send-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifobatch-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "60" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => DropQueue(sqs, url));

        // Interleave two groups on the way in: amber-0, cobalt-0, amber-1, cobalt-1, ...
        var order = Groups.ToDictionary(g => g, _ => new List<string>());
        var sentSeq = new Dictionary<string, BigInteger>();
        for (var i = 0; i < PerGroup; i++)
        {
            foreach (var group in Groups)
            {
                var body = $"{group}-{i}";
                sentSeq[body] = BigInteger.Parse((await sqs.SendMessageAsync(new SendMessageRequest
                {
                    QueueUrl = url, MessageBody = body, MessageGroupId = group,
                    MessageDeduplicationId = $"{group}{i}",
                })).SequenceNumber);
                order[group].Add(body);
            }
        }

        var seen = Groups.ToDictionary(g => g, _ => new List<string>());
        var seqSeen = Groups.ToDictionary(g => g, _ => new List<BigInteger>());
        var longestRun = 0;
        List<List<string>> batches = [];
        var deadline = FidelityTime.StartNew();
        while (seen["amber"].Count + seen["cobalt"].Count < 2 * PerGroup)
        {
            Ensure(deadline.Elapsed.TotalSeconds < 90, $"drained only {Repr(seen)} of {Repr(order)} within 90 s");
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["MessageGroupId", "SequenceNumber"],
            })).Messages ?? [];
            if (msgs.Count == 0)
            {
                continue;
            }

            var batch = msgs.Select(m => (Group: m.Attributes["MessageGroupId"], m.Body, Seq: BigInteger.Parse(m.Attributes["SequenceNumber"]))).ToList();
            batches.Add([.. batch.Select(b => b.Body)]);
            foreach (var group in Groups)
            {
                var inBatch = batch.Where(b => b.Group == group).ToList();
                var bodies = inBatch.Select(b => b.Body).ToList();
                var start = seen[group].Count;
                var expected = order[group].Skip(start).Take(bodies.Count).ToList();
                Ensure(bodies.SequenceEqual(expected),
                    $"group '{group}' in one batch came as [{string.Join(", ", bodies)}]; after [{string.Join(", ", seen[group])}] the next " +
                    $"run of its send order is [{string.Join(", ", expected)}]");
                foreach (var (_, b, s) in inBatch)
                {
                    Ensure(s == sentSeq[b], $"'{b}' was received with sequence number {s}, SendMessage returned {sentSeq[b]}");
                }

                seqSeen[group].AddRange(inBatch.Select(b => b.Seq));
                longestRun = Math.Max(longestRun, bodies.Count);
                seen[group].AddRange(bodies);
            }

            foreach (var m in msgs)
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        var batchesRepr = "[" + string.Join(", ", batches.Select(b => $"[{string.Join(", ", b)}]")) + "]";
        Ensure(Groups.All(g => seen[g].SequenceEqual(order[g])),
            $"received per group {Repr(seen)}, sent {Repr(order)} (batches {batchesRepr})");
        Ensure(longestRun >= 2, $"no batch carried two messages of one group: {batchesRepr}");
        foreach (var (group, seqs) in seqSeen)
        {
            Ensure(seqs.Zip(seqs.Skip(1)).All(p => p.First < p.Second),
                $"group '{group}' sequence numbers across the drain do not rise strictly: [{string.Join(", ", seqs)}]");
        }

        // The approximate counters converge after the deletes; poll them to zero.
        var empty = new Dictionary<string, string> { ["ApproximateNumberOfMessages"] = "0", ["ApproximateNumberOfMessagesNotVisible"] = "0" };
        deadline = FidelityTime.StartNew();
        while (true)
        {
            var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = [.. empty.Keys.Order(StringComparer.Ordinal)],
            })).Attributes ?? [];
            if (counts.Count == empty.Count && empty.All(kv => counts.GetValueOrDefault(kv.Key) == kv.Value))
            {
                break;
            }

            Ensure(deadline.Elapsed.TotalSeconds < 90, $"after every delete the queue still reports {{{string.Join(", ", counts)}}}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static string Repr(Dictionary<string, List<string>> perGroup) =>
        "{" + string.Join(", ", perGroup.Select(kv => $"'{kv.Key}': [{string.Join(", ", kv.Value)}]")) + "}";

    private static async Task DropQueue(AmazonSQSClient sqs, string url)
    {
        var error = await FidelityContext.CaptureError(() => sqs.DeleteQueueAsync(url));
        if (error is not null && error.Code != "AWS.SimpleQueueService.NonExistentQueue")
        {
            throw error.Exception;
        }
    }
}
