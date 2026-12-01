// Translated from behavioral/sqs/check_send_message_batch_refused_entries_keep_their_ids_and_positions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-refused-entries-keep-their-ids-and-positions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchRefusedEntriesKeepTheirIdsAndPositionsRejected
{
    private const string Check = "send-message-batch-refused-entries-keep-their-ids-and-positions-rejected";
    private const string Allowed = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    /// <summary>
    /// SendMessageBatch reports each refused entry under its own request Id, two refusals of one
    /// cause told apart by the 1-based position their message names, and each accepted Id carries
    /// the MessageId and body digest of its own message.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-refused-entries-keep-their-ids-and-positions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-smbpos-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        List<SendMessageBatchRequestEntry> entries =
        [
            new() { Id = "q7", MessageBody = "parcel-seven" },
            new() { Id = "c2", MessageBody = "" },
            new() { Id = "m5", MessageBody = "parcel-five" },
            new() { Id = "a9", MessageBody = "" },
            new() { Id = "x1", MessageBody = "parcel-\x02-stx" },
            new() { Id = "k3", MessageBody = "parcel-three" },
        ];
        var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries });

        var failed = resp.Failed ?? [];
        var rows = failed.ToDictionary(f => f.Id, f => (f.Code, f.Message, f.SenderFault));
        var want = new Dictionary<string, (string, string, bool?)>
        {
            ["c2"] = ("EmptyValue", "No Value Found for SendMessageBatchRequestEntry.2.MessageBody.", true),
            ["a9"] = ("EmptyValue", "No Value Found for SendMessageBatchRequestEntry.4.MessageBody.", true),
            ["x1"] = (
                "InvalidMessageContents",
                "Invalid binary character '#x2' was found in the message body, the set of allowed " +
                $"characters is {Allowed}.",
                true),
        };
        Ensure(failed.Count == 3, $"Failed has {failed.Count} rows, expected 3");
        foreach (var (eid, row) in want)
        {
            var got = rows.TryGetValue(eid, out var r) ? r : default;
            Ensure(got == row, $"entry '{eid}': Failed row {got}, expected {row}");
        }

        var sent = entries.Where(e => !want.ContainsKey(e.Id)).ToDictionary(e => e.Id, e => e.MessageBody);
        var ok = (resp.Successful ?? []).ToDictionary(s => s.Id);
        Ensure(ok.Keys.ToHashSet().SetEquals(sent.Keys),
            $"Successful Ids [{string.Join(", ", ok.Keys.Order(StringComparer.Ordinal))}], expected [{string.Join(", ", sent.Keys.Order(StringComparer.Ordinal))}]");
        foreach (var (eid, body) in sent)
        {
            var digest = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(body)));
            Ensure(ok[eid].MD5OfMessageBody == digest,
                $"entry '{eid}': MD5OfMessageBody {ok[eid].MD5OfMessageBody}, digest of its body {digest}");
        }

        // Each accepted Id's MessageId is the id of the message holding that entry's body.
        var byId = new Dictionary<string, string>();
        var deadline = FidelityTime.StartNew();
        var budget = Math.Max(1.0, Math.Min(60.0, ctx.TimeLeftSeconds - 20));
        while (byId.Count < sent.Count)
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"received only [{string.Join(", ", byId.Values.Order(StringComparer.Ordinal))}] of [{string.Join(", ", sent.Values.Order(StringComparer.Ordinal))}]");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
            {
                byId[m.MessageId] = m.Body;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        var pairs = sent.ToDictionary(kv => ok[kv.Key].MessageId, kv => kv.Value);
        Ensure(byId.Count == pairs.Count && pairs.All(kv => byId.GetValueOrDefault(kv.Key) == kv.Value),
            $"received {byId.Count} message(s) whose id-to-body pairing differs from the Successful rows: " +
            $"bodies [{string.Join(", ", byId.Values.Order(StringComparer.Ordinal))}]");
    }
}
