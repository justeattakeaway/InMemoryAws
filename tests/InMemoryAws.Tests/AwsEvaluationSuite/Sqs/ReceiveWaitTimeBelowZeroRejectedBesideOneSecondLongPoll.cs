// Translated from behavioral/sqs/check_receive_wait_time_below_zero_rejected_beside_one_second_long_poll.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-wait-time-below-zero-rejected-beside-one-second-long-poll</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveWaitTimeBelowZeroRejectedBesideOneSecondLongPoll
{
    /// <summary>
    /// A ReceiveMessage wait of -1 s is refused and leaves the message untouched, while the 1 s
    /// minimum long poll on the same queue delivers it with a receive count of 1.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-wait-time-below-zero-rejected-beside-one-second-long-poll")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-waitfloor-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Tags = new() { ["sim2real"] = "receive-wait-floor" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var body = $"wait-floor-{name[^8..]}";
        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;

        var (answer, error) = await FidelityContext.Capture(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, WaitTimeSeconds = -1, MaxNumberOfMessages = 10,
        }));
        if (error is null)
        {
            throw Fail($"the receive was accepted but should have been refused: {answer}");
        }

        var got = (error.Code ?? "", error.Message ?? "");
        var want = ("InvalidParameterValue",
            "Value -1 for parameter WaitTimeSeconds is invalid. " +
            "Reason: Must be >= 0 and <= 20, if provided.");
        Ensure(got == want, $"ReceiveMessage(WaitTimeSeconds=-1) answered {got}, expected {want}");

        // The legal neighbour: 1 s is the shortest long poll, which queries every server.
        List<Message> msgs = [];
        for (var i = 0; i < 5; i++)
        {
            msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, WaitTimeSeconds = 1, MaxNumberOfMessages = 10,
                MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                break;
            }
        }

        Ensure(msgs.Select(m => m.MessageId).SequenceEqual([sent]),
            $"a 1 s long poll returned [{string.Join(", ", msgs.Select(m => m.MessageId))}], expected the one sent " +
            "message");
        Ensure(msgs[0].Body == body, $"the message body came back as '{msgs[0].Body}'");
        var count = msgs[0].Attributes["ApproximateReceiveCount"];
        Ensure(count == "1",
            $"ApproximateReceiveCount was '{count}' on the first accepted receive; the refused " +
            "receive must not have delivered the message");
    }
}
