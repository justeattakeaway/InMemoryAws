// Translated from behavioral/sqs/check_send_message_batch_total_at_one_mebibyte_accepted_one_byte_over_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-total-at-one-mebibyte-accepted-one-byte-over-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchTotalAtOneMebibyteAcceptedOneByteOverRejected
{
    private const string Check = "send-message-batch-total-at-one-mebibyte-accepted-one-byte-over-rejected";
    private const int Mib = 1_048_576;
    private const int Half = Mib / 2;

    /// <summary>
    /// A SendMessageBatch whose bodies total exactly 1,048,576 bytes is accepted whole, and one
    /// whose bodies total 1,048,577 bytes is refused whole, enqueueing none of its entries.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-total-at-one-mebibyte-accepted-one-byte-over-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-batch-mib-"),
            Attributes = new() { ["MaximumMessageSize"] = Mib.ToString(CultureInfo.InvariantCulture) },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        List<SendMessageBatchRequestEntry> over =
        [
            new() { Id = "o1", MessageBody = new string('p', Half) },
            new() { Id = "o2", MessageBody = new string('q', Half + 1) },
        ];
        var error = await FidelityContext.CaptureError(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = over }));
        if (error is null)
        {
            throw Fail("the over-limit batch was accepted");
        }

        var got = (error.Code, error.Message);
        var expected = (
            "AWS.SimpleQueueService.BatchRequestTooLong",
            $"Batch requests cannot be longer than {Mib} bytes. You have sent {Mib + 1} bytes.");
        Ensure(got == expected, $"a {Mib + 1}-byte batch answered {got}");

        var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "a1", MessageBody = new string('x', Half) },
                new() { Id = "a2", MessageBody = new string('y', Half) },
            ],
        });
        Ensure(sent.Failed is null or { Count: 0 },
            $"the {Mib}-byte batch had failed entries: [{string.Join(", ", (sent.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        Ensure((sent.Successful ?? []).Select(e => e.Id).ToHashSet().SetEquals(["a1", "a2"]),
            $"the {Mib}-byte batch reported ids [{string.Join(", ", (sent.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal))}]");

        // Only the accepted batch's two messages exist: the refused one left nothing behind.
        var lengths = await Collect(sqs, url, 2);
        Ensure(lengths.Count == 2 && lengths.GetValueOrDefault('x') == Half && lengths.GetValueOrDefault('y') == Half,
            $"queue held bodies (first char -> length) {{{string.Join(", ", lengths)}}}, expected x and y of {Half} bytes");
        var stray = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 3 })).Messages ?? [];
        Ensure(stray.Count == 0, $"{stray.Count} further message(s) followed the accepted batch");
    }

    /// <summary>Body length per first character for ``want`` distinct messages, deleting each as read.</summary>
    private static async Task<Dictionary<char, int>> Collect(AmazonSQSClient sqs, string url, int want, double budgetS = 90.0)
    {
        var seen = new Dictionary<char, int>();
        var deadline = FidelityTime.StartNew();
        while (seen.Count < want && deadline.Elapsed.TotalSeconds < budgetS)
        {
            foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
            {
                seen[msg.Body[0]] = msg.Body.Length;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        Ensure(seen.Count == want, $"read {seen.Count} of {want} messages within {budgetS}s: {{{string.Join(", ", seen)}}}");
        return seen;
    }
}
