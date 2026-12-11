// Translated from behavioral/sqs/check_receive_with_zero_visibility_timeout_leaves_the_message_receivable_and_undeleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-with-zero-visibility-timeout-leaves-the-message-receivable-and-undeleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveWithZeroVisibilityTimeoutLeavesTheMessageReceivableAndUndeleted
{
    private const string Check = "receive-with-zero-visibility-timeout-leaves-the-message-receivable-and-undeleted";
    private const string QueueVisibilityS = "600";

    /// <summary>
    /// A received message is not deleted: under the queue's timeout it goes in flight and is hidden,
    /// while a receive with VisibilityTimeout=0 leaves it visible to the next receive, count 2.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-with-zero-visibility-timeout-leaves-the-message-receivable-and-undeleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var nonce = Guid.NewGuid().ToString("N")[..10];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sqs-viszero-"),
            Attributes = new() { ["VisibilityTimeout"] = QueueVisibilityS },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        // Twin control: a receive under the queue's 600 s timeout puts the message in flight.
        var heldId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = $"held-{nonce}" })).MessageId;
        var held = await Pull(sqs, url, heldId, budgetS: 60.0);
        await Settle(sqs, url, ("0", "1"), "after a receive under the queue timeout");
        var hidden = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 3 })).Messages ?? [];
        Ensure(hidden.Count == 0,
            $"an in-flight message inside its {QueueVisibilityS}s timeout was handed out again: " +
            $"[{string.Join(", ", hidden.Select(m => m.Body))}]");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = held.ReceiptHandle });
        await Settle(sqs, url, ("0", "0"), "after deleting the in-flight control");

        // Subject: VisibilityTimeout=0 on the receive itself; nothing deletes the message.
        var body = $"released-{nonce}";
        var mid = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;
        var first = await Pull(sqs, url, mid, budgetS: 60.0, visibilityTimeout: 0);
        Ensure(first.Attributes["ApproximateReceiveCount"] == "1",
            $"first receive count was '{first.Attributes["ApproximateReceiveCount"]}', expected '1'");
        var second = await Pull(sqs, url, mid, budgetS: 60.0);
        Ensure((second.Body, second.Attributes["ApproximateReceiveCount"]) == (body, "2"),
            "the zero-timeout receive should leave the message in the queue for the next receive; " +
            $"got body '{second.Body}' with count '{second.Attributes["ApproximateReceiveCount"]}'");
        Ensure(second.ReceiptHandle != first.ReceiptHandle,
            "each receive of the message must issue a new receipt handle, but both were equal");
        await Settle(sqs, url, ("0", "1"), "after the second receive under the queue timeout");

        // Only an explicit delete removes it.
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = second.ReceiptHandle });
        await Settle(sqs, url, ("0", "0"), "after deleting the twice-received message");
    }

    /// <summary>Long-poll until the message with ``message_id`` is returned; raise when the budget runs out.</summary>
    private static async Task<Message> Pull(AmazonSQSClient sqs, string url, string messageId, double budgetS, int? visibilityTimeout = null)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var request = new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            };
            if (visibilityTimeout is { } v)
            {
                request.VisibilityTimeout = v;
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(request)).Messages ?? [])
            {
                if (m.MessageId == messageId)
                {
                    return m;
                }
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"message was not received within {budgetS:F0}s");
            }
        }
    }

    /// <summary>Poll the (visible, in-flight) counters until they equal ``want``; raise with the last pair.</summary>
    private static async Task Settle(AmazonSQSClient sqs, string url, (string, string) want, string label, double budgetS = 60.0)
    {
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var a = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
            var seen = (a[names[0]], a[names[1]]);
            if (seen == want)
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{label}: (visible, in-flight) stayed {seen}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
