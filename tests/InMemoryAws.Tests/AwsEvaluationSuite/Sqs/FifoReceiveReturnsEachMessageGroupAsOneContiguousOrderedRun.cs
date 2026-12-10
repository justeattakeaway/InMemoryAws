// Translated from behavioral/sqs/check_fifo_receive_returns_each_message_group_as_one_contiguous_ordered_run.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-returns-each-message-group-as-one-contiguous-ordered-run</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoReceiveReturnsEachMessageGroupAsOneContiguousOrderedRun
{
    private const string Check = "fifo-receive-returns-each-message-group-as-one-contiguous-ordered-run";
    private static readonly string[] Groups = ["north", "south", "east"];
    private const int PerGroup = 3;

    /// <summary>
    /// Messages of three FIFO groups sent interleaved come back grouped: within every receive each
    /// group is one contiguous run, and across receives every group arrives whole in send order.
    ///
    /// Reference: https://repost.aws/knowledge-center/sqs-fifo-messages-not-returned
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-returns-each-message-group-as-one-contiguous-ordered-run")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-fifogrp-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var runId = Guid.NewGuid().ToString("N")[..8];
        var expected = Groups.ToDictionary(g => g, g => Enumerable.Range(0, PerGroup).Select(n => $"{g}-{n}-{runId}").ToList());
        for (var n = 0; n < PerGroup; n++)
        {
            foreach (var g in Groups)
            {
                await sqs.SendMessageAsync(new SendMessageRequest
                {
                    QueueUrl = url, MessageBody = expected[g][n], MessageGroupId = g,
                    MessageDeduplicationId = $"{g}-{n}-{runId}",
                });
            }
        }

        var seen = Groups.ToDictionary(g => g, _ => new List<string>());
        var total = Groups.Length * PerGroup;
        var deadline = FidelityTime.StartNew();
        while (seen.Values.Sum(s => s.Count) < total && deadline.Elapsed.TotalSeconds < 90)
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, VisibilityTimeout = 120,
                MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
            var order = batch.Select(m => m.Attributes["MessageGroupId"]).ToList();
            var runs = Runs(order);
            Ensure(runs.Count == runs.Distinct().Count(),
                $"one receive interleaved message groups: batch group order [{string.Join(", ", order)}]");
            foreach (var m in batch)
            {
                var g = m.Attributes["MessageGroupId"];
                seen[g].Add(m.Body);
                Ensure(seen[g].SequenceEqual(expected[g].Take(seen[g].Count)),
                    $"group '{g}' has so far come back as [{string.Join(", ", seen[g])}], which is not its send order " +
                    $"[{string.Join(", ", expected[g])}]");
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        Ensure(Groups.All(g => seen[g].SequenceEqual(expected[g])),
            $"the queue delivered {Repr(seen)} per group, expected every group whole in send order {Repr(expected)}");
    }

    private static string Repr(Dictionary<string, List<string>> perGroup) =>
        "{" + string.Join(", ", perGroup.Select(kv => $"'{kv.Key}': [{string.Join(", ", kv.Value)}]")) + "}";

    /// <summary>The group of each maximal run of equal neighbours, in batch order.</summary>
    private static List<string> Runs(List<string> groups)
    {
        List<string> output = [];
        foreach (var g in groups)
        {
            if (output.Count == 0 || output[^1] != g)
            {
                output.Add(g);
            }
        }

        return output;
    }

    /// <summary>A cleanup running <paramref name="undo"/> where any failure but the resource's not-found code raises.</summary>
    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
}
