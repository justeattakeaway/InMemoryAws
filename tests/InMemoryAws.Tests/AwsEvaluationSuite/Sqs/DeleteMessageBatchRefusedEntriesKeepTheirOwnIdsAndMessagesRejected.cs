// Translated from behavioral/sqs/check_delete_message_batch_refused_entries_keep_their_own_ids_and_messages_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delete-message-batch-refused-entries-keep-their-own-ids-and-messages-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteMessageBatchRefusedEntriesKeepTheirOwnIdsAndMessagesRejected
{
    private const string Check = "delete-message-batch-refused-entries-keep-their-own-ids-and-messages-rejected";
    private const string Junk = "this-string-was-never-issued-as-a-handle";

    /// <summary>
    /// DeleteMessageBatch reports each refused entry under its own request Id with a message about
    /// its own handle, wherever it sits in the batch, and deletes exactly the accepted entries' messages.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_DeleteMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.delete-message-batch-refused-entries-keep-their-own-ids-and-messages-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var mine = await QueueWith(ctx, sqs, "mine", ["own-alpha", "own-beta"]);
        var theirs = await QueueWith(ctx, sqs, "theirs", ["other-gamma", "other-delta"]);
        var own = await Take(ctx, sqs, mine, ["own-alpha", "own-beta"], hideS: 120);
        var other = await Take(ctx, sqs, theirs, ["other-gamma", "other-delta"], hideS: 3);

        var resp = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = mine,
            Entries =
            [
                new() { Id = "z-delta", ReceiptHandle = other["other-delta"] },
                new() { Id = "m-alpha", ReceiptHandle = own["own-alpha"] },
                new() { Id = "q-junk", ReceiptHandle = Junk },
                new() { Id = "b-gamma", ReceiptHandle = other["other-gamma"] },
                new() { Id = "k-beta", ReceiptHandle = own["own-beta"] },
            ],
        });

        var ok = (resp.Successful ?? []).Select(s => s.Id).ToList();
        Ensure(ok.Order(StringComparer.Ordinal).SequenceEqual(["k-beta", "m-alpha"]),
            $"Successful Ids [{string.Join(", ", ok)}], expected k-beta and m-alpha");
        var failedRows = resp.Failed ?? [];
        var failed = failedRows.ToDictionary(f => f.Id, f => (f.Code, f.Message, f.SenderFault));
        var want = new Dictionary<string, (string, string, bool?)>
        {
            ["z-delta"] = ("ReceiptHandleIsInvalid", $"The receipt handle \"{other["other-delta"]}\" is not valid for this queue.", true),
            ["q-junk"] = ("ReceiptHandleIsInvalid", "The input receipt handle is invalid.", true),
            ["b-gamma"] = ("ReceiptHandleIsInvalid", $"The receipt handle \"{other["other-gamma"]}\" is not valid for this queue.", true),
        };
        Ensure(failedRows.Count == 3, $"Failed has {failedRows.Count} rows, expected 3");
        foreach (var (eid, row) in want)
        {
            var got = failed.TryGetValue(eid, out var r) ? r : default;
            Ensure(got == row, $"entry '{eid}': Failed row {got}, expected {row}");
        }

        // The other queue's messages were untouched: both come back once their visibility lapses.
        var back = await Take(ctx, sqs, theirs, ["other-gamma", "other-delta"], hideS: 60);
        Ensure(back.Keys.ToHashSet().SetEquals(["other-gamma", "other-delta"]),
            $"other queue returned [{string.Join(", ", back.Keys.Order(StringComparer.Ordinal))}]");

        // Only the accepted entries' messages are gone from the addressed queue.
        List<string> attrs = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        var budget = BudgetSeconds(ctx, 90.0, 20);
        while (true)
        {
            var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = mine, AttributeNames = attrs })).Attributes!;
            if (attrs.All(a => counts[a] == "0"))
            {
                break;
            }

            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"accepted deletes left messages on the queue: {{{string.Join(", ", counts)}}}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>A wait bounded by cap_s and by the runner's remaining time less reserve_s, at least 1 s.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capSeconds, double reserveSeconds = 0.0) =>
        Math.Max(1.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - reserveSeconds));

    private static async Task<string> QueueWith(FidelityContext ctx, AmazonSQSClient sqs, string label, List<string> bodies)
    {
        var name = FidelityContext.UniqueName($"sim2real-dmbid-{label}-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        foreach (var body in bodies)
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        }

        return url;
    }

    /// <summary>Receive until every body in ``bodies`` is in hand; map body -> receipt handle.</summary>
    private static async Task<Dictionary<string, string>> Take(FidelityContext ctx, AmazonSQSClient sqs, string url, HashSet<string> bodies, int hideS)
    {
        var held = new Dictionary<string, string>();
        var deadline = FidelityTime.StartNew();
        var budget = BudgetSeconds(ctx, 90.0, 30);
        while (!bodies.IsSubsetOf(held.Keys))
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"received only [{string.Join(", ", held.Keys.Order(StringComparer.Ordinal))}] of [{string.Join(", ", bodies.Order(StringComparer.Ordinal))}]");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = hideS,
            })).Messages ?? [])
            {
                held[m.Body] = m.ReceiptHandle;
            }
        }

        return held;
    }
}
