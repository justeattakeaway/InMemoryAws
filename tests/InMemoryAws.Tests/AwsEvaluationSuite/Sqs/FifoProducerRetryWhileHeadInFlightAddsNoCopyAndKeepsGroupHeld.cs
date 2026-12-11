// Translated from behavioral/sqs/check_fifo_producer_retry_while_head_in_flight_adds_no_copy_and_keeps_group_held.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-producer-retry-while-head-in-flight-adds-no-copy-and-keeps-group-held</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoProducerRetryWhileHeadInFlightAddsNoCopyAndKeepsGroupHeld
{
    private const string Check = "fifo-producer-retry-while-head-in-flight-adds-no-copy-and-keeps-group-held";
    private static readonly string[] GoneCodes = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];

    /// <summary>
    /// A FIFO producer retry of a message a consumer holds in flight is absorbed: no second copy
    /// appears, the group stays held behind the in-flight head, and once released the same message
    /// is redelivered before the next one.
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-producer-retry-while-head-in-flight-adds-no-copy-and-keeps-group-held")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-inflightretry-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), GoneCodes));

        var (headBody, nextBody) = ($"head-{name}", $"next-{name}");
        var sent = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = headBody, MessageGroupId = "g", MessageDeduplicationId = "head",
        });

        var held = await FirstReceive(sqs, url);
        Ensure(held.MessageId == sent.MessageId, "the first receive did not return the head message");

        var again = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = headBody, MessageGroupId = "g", MessageDeduplicationId = "head",
        });
        Ensure(again.MessageId == sent.MessageId,
            $"retry while in flight returned MessageId '{again.MessageId}', expected the original");
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = nextBody, MessageGroupId = "g", MessageDeduplicationId = "next",
        });

        // The head is in flight for 120 s, so its group must yield nothing to a second consumer.
        var blocked = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(blocked.Count == 0,
            $"group with an in-flight head returned [{string.Join(", ", blocked.Select(m => m.Body))}]");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = held.ReceiptHandle, VisibilityTimeout = 0,
        });
        var delivered = await Drain(sqs, url);
        var bodies = delivered.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual([headBody, nextBody]),
            $"after release the group delivered [{string.Join(", ", bodies)}], expected [{headBody}, {nextBody}]");
        Ensure(delivered[0].MessageId == sent.MessageId, "the released head came back under a new id");
        var count = delivered[0].Attributes["ApproximateReceiveCount"];
        Ensure(count == "2", $"redelivered head has ApproximateReceiveCount '{count}', expected '2'");
    }

    /// <summary>The first message a bounded series of long polls returns.</summary>
    private static async Task<Message> FirstReceive(AmazonSQSClient sqs, string url, double budgetS = 30.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2, VisibilityTimeout = 120,
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }

            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no message became receivable within {budgetS}s");
            }
        }
    }

    /// <summary>Messages received then deleted, in order, until two long polls in a row return none.</summary>
    private static async Task<List<Message>> Drain(AmazonSQSClient sqs, string url, double budgetS = 60.0)
    {
        List<Message> output = [];
        var idle = 0;
        var deadline = FidelityTime.StartNew();
        while (idle < 2)
        {
            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"drain did not settle within {budgetS}s; {output.Count} so far");
            }

            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages ?? [];
            idle = msgs.Count > 0 ? 0 : idle + 1;
            foreach (var msg in msgs)
            {
                output.Add(msg);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return output;
    }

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
