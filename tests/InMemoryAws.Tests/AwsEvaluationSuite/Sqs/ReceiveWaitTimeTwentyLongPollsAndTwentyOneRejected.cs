// Translated from behavioral/sqs/check_receive_wait_time_twenty_long_polls_and_twenty_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-wait-time-twenty-long-polls-and-twenty-one-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveWaitTimeTwentyLongPollsAndTwentyOneRejected
{
    private const string Check = "receive-wait-time-twenty-long-polls-and-twenty-one-rejected";

    /// <summary>
    /// ReceiveMessage accepts WaitTimeSeconds up to 20 and long-polls a queue whose own wait is 0;
    /// 21 is refused before any message is taken, so the waiting message stays unreceived.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-wait-time-twenty-long-polls-and-twenty-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-waitbound-"),
            Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = "0", ["VisibilityTimeout"] = "60" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "waiting-message" });
        var (result, error) = await FidelityContext.Capture(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 21,
        }));
        if (error is null)
        {
            throw Fail($"expected a refusal, but the call returned {result}");
        }

        var got = (error.Code, error.Message);
        Ensure(got == ("InvalidParameterValue",
            "Value 21 for parameter WaitTimeSeconds is invalid. Reason: Must be >= 0 and <= 20, if provided."),
            $"WaitTimeSeconds=21 gave {got}");

        // At the limit the same call is accepted, and the refused call took nothing: first receive.
        var held = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20,
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        })).Messages ?? [];
        Ensure(held.Select(m => m.Body).SequenceEqual(["waiting-message"]),
            $"WaitTimeSeconds=20 returned [{string.Join(", ", held.Select(m => m.Body))}]");
        Ensure(held[0].Attributes["ApproximateReceiveCount"] == "1",
            $"receive count after the refused call was {{{string.Join(", ", held[0].Attributes.Select(kv => $"'{kv.Key}': '{kv.Value}'"))}}}, expected 1");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = held[0].ReceiptHandle });

        // On the now-empty queue a 20 s poll stays open and returns a message sent while it waits.
        var poller = FidelityTime.Run(async () =>
            (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20 })).Messages ?? []);

        // fixed-wait: lets the poll reach the queue before the message it must catch is sent
        await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "arrived-mid-poll" });
        var finished = await FidelityTime.WaitAsync(poller, TimeSpan.FromSeconds(60));
        Ensure(finished, "the 20 s ReceiveMessage did not return within 60 s");
        Ensure(!poller.IsFaulted, $"the 20 s ReceiveMessage raised {poller.Exception?.InnerException}");
        var msgs = await poller;
        var bodies = msgs.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["arrived-mid-poll"]), $"the open 20 s poll returned [{string.Join(", ", bodies)}]");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msgs[0].ReceiptHandle });
    }
}
