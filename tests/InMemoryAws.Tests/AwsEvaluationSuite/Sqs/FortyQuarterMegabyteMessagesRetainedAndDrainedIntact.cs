// Translated from behavioral/sqs/check_forty_quarter_megabyte_messages_retained_and_drained_intact.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.forty-quarter-megabyte-messages-retained-and-drained-intact</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class FortyQuarterMegabyteMessagesRetainedAndDrainedIntact
{
    private const int Size = 256_000;
    private const int Single = 20;
    private const int Batches = 10;
    private const int PerBatch = 2;
    private const int Total = Single + Batches * PerBatch;

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A standard queue accepts and retains forty 256,000-byte messages (about 10 MB) with no
    /// refusal, counts all forty as available, and hands every body back byte-for-byte on receive.
    /// </summary>
    [Test]
    [DisplayName("sqs.forty-quarter-megabyte-messages-retained-and-drained-intact")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-bulk-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["VisibilityTimeout"] = "300" }, Tags = new() { ["sim2real"] = "sqs-bulk-retention" },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        Ensure(url.EndsWith($"/{name}", StringComparison.Ordinal), $"CreateQueue returned QueueUrl '{url}' for queue '{name}'");

        var bodies = Enumerable.Range(0, Total).ToDictionary(i => i, Body);
        Ensure(bodies.Values.All(b => Encoding.UTF8.GetByteCount(b) == Size), "assert all(len(b.encode('utf-8')) == _SIZE for b in bodies.values())");
        var expectedMd5 = bodies.ToDictionary(kv => kv.Key, kv => Md5(kv.Value));
        var sentIds = new Dictionary<string, int>();
        for (var i = 0; i < Single; i++)
        {
            var output = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = bodies[i] });
            Ensure(Uuid().IsMatch(output.MessageId ?? ""), $"SendMessage {i} MessageId '{output.MessageId}'");
            Ensure(output.MD5OfMessageBody == expectedMd5[i], $"SendMessage {i} MD5OfMessageBody '{output.MD5OfMessageBody}', expected '{expectedMd5[i]}'");
            sentIds[output.MessageId!] = i;
        }

        for (var b = 0; b < Batches; b++)
        {
            var first = Single + b * PerBatch;
            var entries = Enumerable.Range(first, PerBatch).Select(j => new SendMessageBatchRequestEntry { Id = $"m{j}", MessageBody = bodies[j] }).ToList();
            var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries });
            Ensure((output.Failed ?? []).Count == 0,
                $"SendMessageBatch {b} had failed entries [{string.Join(", ", (output.Failed ?? []).Select(f => $"({f.Id}, {f.Code}, {f.Message})"))}]");
            var ok = (output.Successful ?? []).ToDictionary(e => e.Id);
            Ensure(ok.Keys.Order(StringComparer.Ordinal).SequenceEqual(entries.Select(e => e.Id).Order(StringComparer.Ordinal)),
                $"SendMessageBatch {b} succeeded for {SqsFidelity.Repr(ok.Keys.Order(StringComparer.Ordinal))}");
            for (var j = first; j < first + PerBatch; j++)
            {
                var entry = ok[$"m{j}"];
                Ensure(Uuid().IsMatch(entry.MessageId), $"batch entry m{j} MessageId '{entry.MessageId}'");
                Ensure(entry.MD5OfMessageBody == expectedMd5[j], $"batch entry m{j} MD5OfMessageBody '{entry.MD5OfMessageBody}'");
                sentIds[entry.MessageId] = j;
            }
        }

        Ensure(sentIds.Count == Total, $"{sentIds.Count} distinct MessageIds for {Total} sends");
        await PollCounts(ctx, sqs, url, (Total, 0), 120.0);

        var received = new Dictionary<int, string>();
        var deadline = FidelityTime.StartNew();
        var budget = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0));
        while (received.Count < Total)
        {
            Ensure(deadline.Elapsed.TotalSeconds < budget,
                $"drained {received.Count} of {Total} messages; missing [{string.Join(", ", bodies.Keys.Except(received.Keys).Order())}]");
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            List<DeleteMessageBatchRequestEntry> handles = [];
            for (var k = 0; k < msgs.Count; k++)
            {
                var m = msgs[k];
                Ensure(sentIds.TryGetValue(m.MessageId, out var idx), $"received a MessageId no send returned: '{m.MessageId}'");
                Ensure(m.MD5OfBody == expectedMd5[idx], $"message {idx} MD5OfBody '{m.MD5OfBody}'");
                Ensure(m.Body == bodies[idx], $"message {idx} body differs: {m.Body.Length} bytes starting '{m.Body[..Math.Min(24, m.Body.Length)]}'");
                received[idx] = m.MessageId;
                handles.Add(new() { Id = $"d{k}", ReceiptHandle = m.ReceiptHandle });
            }

            if (handles.Count > 0)
            {
                var output = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest { QueueUrl = url, Entries = handles });
                Ensure((output.Failed ?? []).Count == 0, $"DeleteMessageBatch failed entries [{string.Join(", ", (output.Failed ?? []).Select(f => f.Id))}]");
            }
        }

        Ensure(received.Keys.Order().SequenceEqual(Enumerable.Range(0, Total)), $"drained indexes [{string.Join(", ", received.Keys.Order())}]");
        await PollCounts(ctx, sqs, url, (0, 0), 120.0);
        var left = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [];
        Ensure(left.Count == 0, $"{left.Count} message(s) still received after every message was deleted");
    }

    /// <summary>A distinct ASCII body of exactly <see cref="Size"/> bytes for message <paramref name="i"/>.</summary>
    private static string Body(int i)
    {
        var head = $"payload-{i:00}:";
        var fill = "abcdefghijklmnopqrstuvwxyz0123456789"[i % 36];
        return head + new string(fill, Size - head.Length);
    }

    private static string Md5(string text) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Read the approximate counts until they equal <paramref name="want"/>; raise with the last read on timeout.</summary>
    private static async Task PollCounts(FidelityContext ctx, AmazonSQSClient sqs, string url, (int, int) want, double budgetS)
    {
        var budget = Math.Max(10.0, Math.Min(budgetS, ctx.TimeLeftSeconds - 30.0));
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var (visible, inFlight) = await SqsFidelity.Counts(sqs, url);
            var got = (int.Parse(visible, System.Globalization.CultureInfo.InvariantCulture), int.Parse(inFlight, System.Globalization.CultureInfo.InvariantCulture));
            if (got == want)
            {
                return;
            }

            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"approximate (visible, in-flight) counts stayed {got}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
