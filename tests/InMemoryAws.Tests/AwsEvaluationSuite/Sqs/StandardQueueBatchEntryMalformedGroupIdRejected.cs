// Translated from behavioral/sqs/check_standard_queue_batch_entry_malformed_group_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-batch-entry-malformed-group-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueBatchEntryMalformedGroupIdRejected
{
    private const string Check = "standard-queue-batch-entry-malformed-group-id-rejected";
    private const string BadGroup = "shard 4";
    private const string GoodGroup = "shard-4";

    // The batch entry's reason ends without the period the single-send refusal carries.
    private const string EntryRefusal =
        "MessageGroupId can only include alphanumeric and punctuation characters. 1 to 128 in length";

    /// <summary>
    /// SendMessageBatch to a standard queue fails an entry whose MessageGroupId holds a space on its
    /// own, as a sender fault; the entry beside it and the id's legal neighbour deliver with their ids.
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-batch-entry-malformed-group-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-stdbatchgrp-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var mixed = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "ungrouped", MessageBody = "kept-ungrouped" },
                new() { Id = "spaced", MessageBody = "refused-spaced", MessageGroupId = BadGroup },
            ],
        });
        var failed = mixed.Failed ?? [];
        Ensure(failed.Select(f => f.Id).SequenceEqual(["spaced"]),
            $"exactly the 'spaced' entry must fail; Failed was [{string.Join(", ", failed.Select(f => (f.Id, f.Code, f.Message)))}]");
        var got = (failed[0].Code, failed[0].Message);
        Ensure(got == ("InvalidParameterValue", EntryRefusal),
            $"expected ('InvalidParameterValue', '{EntryRefusal}'), got {got}");
        Ensure(failed[0].SenderFault == true,
            $"the refused entry must be a sender fault; SenderFault was {failed[0].SenderFault}");
        var kept = (mixed.Successful ?? []).Select(e => e.Id).ToList();
        Ensure(kept.SequenceEqual(["ungrouped"]), $"the entry beside it must succeed alone; Successful ids [{string.Join(", ", kept)}]");

        // legal neighbour: the same group id with the space replaced by punctuation
        var control = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [new() { Id = "spaced", MessageBody = "accepted-hyphenated", MessageGroupId = GoodGroup }],
        });
        Ensure(control.Failed is null or { Count: 0 },
            $"the control entry failed: [{string.Join(", ", (control.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");

        var seen = new Dictionary<string, string?>();
        var started = FidelityTime.StartNew();
        double? firstAt = null;
        while (seen.Count < 2 && started.Elapsed.TotalSeconds < 30)
        {
            var received = await Receive(sqs, url);
            if (received.Count > 0 && firstAt is null)
            {
                firstAt = started.Elapsed.TotalSeconds;
            }

            foreach (var (k, v) in received)
            {
                seen[k] = v;
            }
        }

        // hold on past the expected two, so a delivered refused entry is caught
        var hold = FidelityTime.StartNew();
        var window = Math.Max(10.0, 3 * (firstAt ?? 0.0));
        while (hold.Elapsed.TotalSeconds < window)
        {
            foreach (var (k, v) in await Receive(sqs, url))
            {
                seen[k] = v;
            }
        }

        Ensure(seen.Count == 2 && seen.TryGetValue("kept-ungrouped", out var ungrouped) && ungrouped is null
               && seen.TryGetValue("accepted-hyphenated", out var hyphenated) && hyphenated == GoodGroup,
            "the queue must hold the surviving entry and the control with its group id, and never " +
            $"the refused entry; received {{{string.Join(", ", seen.Select(kv => $"'{kv.Key}': {(kv.Value is null ? "None" : $"'{kv.Value}'")}"))}}}");
    }

    /// <summary>Body to surfaced MessageGroupId for one receive of up to ten messages, each deleted.</summary>
    private static async Task<Dictionary<string, string?>> Receive(AmazonSQSClient sqs, string url)
    {
        var seen = new Dictionary<string, string?>();
        foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
            MessageSystemAttributeNames = ["MessageGroupId"],
        })).Messages ?? [])
        {
            seen[m.Body] = (m.Attributes ?? []).GetValueOrDefault("MessageGroupId");
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return seen;
    }

    /// <summary>A cleanup running <paramref name="undo"/> that returns only on the resource's own not-found codes.</summary>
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
