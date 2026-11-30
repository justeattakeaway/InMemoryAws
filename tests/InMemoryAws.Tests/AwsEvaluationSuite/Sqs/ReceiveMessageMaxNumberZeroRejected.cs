// Translated from behavioral/sqs/check_receive_message_max_number_zero_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-message-max-number-zero-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveMessageMaxNumberZeroRejected
{
    private const string Check = "receive-message-max-number-zero-rejected";

    /// <summary>
    /// ReceiveMessage refuses MaxNumberOfMessages 0 and takes nothing in flight, while the lowest
    /// legal value, 1, hands out exactly one message per call from a queue holding three.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-message-max-number-zero-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-recv-zero-"),
            Attributes = new() { ["VisibilityTimeout"] = "300" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var bodies = Enumerable.Range(0, 3).Select(i => $"zero-bound-{i}").ToHashSet();
        await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = bodies.Order(StringComparer.Ordinal).Select((b, i) => new SendMessageBatchRequestEntry { Id = $"e{i}", MessageBody = b }).ToList(),
        });
        await UntilDepth(sqs, url, (3, 0));

        var error = await FidelityContext.CaptureError(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 0 }));
        if (error is null)
        {
            throw Fail("ReceiveMessage was expected to be refused but returned successfully");
        }

        var got = (error.Code, error.Message);
        var expected = (
            "InvalidParameterValue",
            "Value 0 for parameter MaxNumberOfMessages is invalid. Reason: Must be between 1 and 10, " +
            "if provided.");
        Ensure(got == expected, $"ReceiveMessage with MaxNumberOfMessages 0 answered {got}");
        await UntilDepth(sqs, url, (3, 0));

        var taken = new List<Message>();
        for (var n = 0; n < 3; n++)
        {
            var deadline = FidelityTime.StartNew();
            List<Message> batch = [];
            while (batch.Count == 0 && deadline.Elapsed.TotalSeconds < 60)
            {
                batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 5 })).Messages ?? [];
            }

            Ensure(batch.Count == 1, $"MaxNumberOfMessages 1 returned {batch.Count} message(s)");
            taken.Add(batch[0]);
        }

        Ensure(taken.Select(m => m.Body).ToHashSet().SetEquals(bodies),
            $"three single receives returned bodies [{string.Join(", ", taken.Select(m => m.Body).Order(StringComparer.Ordinal))}]");
        await UntilDepth(sqs, url, (0, 3));
        foreach (var msg in taken)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        await UntilDepth(sqs, url, (0, 0));
    }

    private static async Task<(int, int)> Depth(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes!;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture));
    }

    /// <summary>Poll the approximate counters until they read ``want`` (visible, in flight).</summary>
    private static async Task UntilDepth(AmazonSQSClient sqs, string url, (int, int) want, double budgetS = 90.0)
    {
        var deadline = FidelityTime.StartNew();
        var last = await Depth(sqs, url);
        while (last != want)
        {
            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"queue counters stayed at {last}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            last = await Depth(sqs, url);
        }
    }
}
