// Translated from behavioral/sqs/check_standard_queue_batch_entry_group_id_over_128_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-batch-entry-group-id-over-128-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueBatchEntryGroupIdOver128CharactersRejected
{
    private const string Check = "standard-queue-batch-entry-group-id-over-128-characters-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private static readonly string AtLimit = "tenant/" + new string('q', 121);
    private static readonly string OverLimit = AtLimit + "z";

    /// <summary>
    /// A standard queue's SendMessageBatch fails alone, as a sender fault, the entry whose
    /// MessageGroupId is 129 characters and never enqueues it; its 128-character neighbour and an
    /// ungrouped entry are delivered, the former carrying its group id verbatim.
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-batch-entry-group-id-over-128-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        Ensure(AtLimit.Length == 128 && OverLimit.Length == 129, "group id fixtures have wrong lengths");
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sqs-bgrp-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(DeleteQueueLater(sqs, url));

        var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "atlimit", MessageBody = "grp-128", MessageGroupId = AtLimit },
                new() { Id = "overlimit", MessageBody = "grp-129", MessageGroupId = OverLimit },
                new() { Id = "nogroup", MessageBody = "grp-none" },
            ],
        });
        var okIds = (sent.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(okIds.SequenceEqual(["atlimit", "nogroup"]), $"Successful ids were [{string.Join(", ", okIds)}], expected atlimit and nogroup");
        var failures = (sent.Failed ?? []).Select(e => (e.Id, e.Code, e.Message, e.SenderFault)).ToList();
        // The batch entry carries the bare rule, without the value, wrapper or final period.
        (string, string, string, bool?)[] want =
        [
            ("overlimit", "InvalidParameterValue",
                "MessageGroupId can only include alphanumeric and punctuation characters. " +
                "1 to 128 in length", true),
        ];
        Ensure(failures.SequenceEqual(want),
            $"the 129-character entry must fail alone as [{string.Join(", ", want)}], got [{string.Join(", ", failures)}]");

        var (latency, got) = await Gather(sqs, url, ["grp-128", "grp-none"]);
        var end = FidelityTime.StartNew();
        var window = Math.Max(10.0, 3 * latency);
        while (end.Elapsed.TotalSeconds < window)
        {
            foreach (var (k, v) in await Take(sqs, url))
            {
                got[k] = v;
            }
        }

        Ensure(got.Count == 2 && got.TryGetValue("grp-128", out var g128) && g128 == AtLimit
               && got.TryGetValue("grp-none", out var gNone) && gNone is null,
            "accepted entries must arrive with their own MessageGroupId (none for the ungrouped one), " +
            $"got {{{string.Join(", ", got.Select(kv => $"'{kv.Key}': {(kv.Value is null ? "None" : $"'{kv.Value}'")}"))}}}");
    }

    /// <summary>Teardown for the queue at <paramref name="url"/> that tolerates only its own not-found code.</summary>
    private static Func<Task> DeleteQueueLater(AmazonSQSClient sqs, string url)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(() => sqs.DeleteQueueAsync(url));
            if (error is not null && error.Code != Gone)
            {
                throw error.Exception;
            }
        };

    /// <summary>Body -> MessageGroupId of what one short receive returns; each message is deleted.</summary>
    private static async Task<Dictionary<string, string?>> Take(AmazonSQSClient sqs, string url)
    {
        var output = new Dictionary<string, string?>();
        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1,
            MessageSystemAttributeNames = ["MessageGroupId"],
        });
        foreach (var msg in resp.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            output[msg.Body] = (msg.Attributes ?? []).GetValueOrDefault("MessageGroupId");
        }

        return output;
    }

    /// <summary>(seconds until every body in <paramref name="expect"/> was received, body -> group id of all received).</summary>
    private static async Task<(double, Dictionary<string, string?>)> Gather(AmazonSQSClient sqs, string url, HashSet<string> expect, double budgetS = 60.0)
    {
        var start = FidelityTime.StartNew();
        var got = new Dictionary<string, string?>();
        while (!expect.IsSubsetOf(got.Keys))
        {
            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"within {budgetS}s only [{string.Join(", ", got.Keys.Order(StringComparer.Ordinal))}] arrived of [{string.Join(", ", expect.Order(StringComparer.Ordinal))}]");
            }

            foreach (var (k, v) in await Take(sqs, url))
            {
                got[k] = v;
            }
        }

        return (start.Elapsed.TotalSeconds, got);
    }
}
