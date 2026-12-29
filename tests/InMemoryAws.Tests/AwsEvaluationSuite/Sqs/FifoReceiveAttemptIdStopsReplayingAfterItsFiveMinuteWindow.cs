// Translated from behavioral/sqs/check_fifo_receive_attempt_id_stops_replaying_after_its_five_minute_window.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-attempt-id-stops-replaying-after-its-five-minute-window</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class FifoReceiveAttemptIdStopsReplayingAfterItsFiveMinuteWindow
{
    private const string Check = "fifo-receive-attempt-id-stops-replaying-after-its-five-minute-window";
    private const int WindowS = 300;
    private const int LateS = 270;

    /// <summary>
    /// A FIFO ReceiveRequestAttemptId replays its receive for 5 minutes only: after that the same
    /// id makes a new receive, which skips the still-locked group and hands out the next group's head.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ReceiveMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-attempt-id-stops-replaying-after-its-five-minute-window")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-attwin-") + ".fifo";
        // The visibility timeout outlasts the window, so the first group stays locked throughout.
        var url = await Create(ctx, sqs, name, Check, new()
        {
            ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true", ["VisibilityTimeout"] = "900",
        });
        Ensure(new Uri(url).AbsolutePath == $"/{ctx.Account}/{name}", $"CreateQueue answered the URL '{url}'");

        var sentIds = new Dictionary<string, string>();
        foreach (var (body, group) in new[] { ("group-a-head", "group-a"), ("group-b-head", "group-b") })
        {
            var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = group });
            sentIds[body] = MessageId(sent.MessageId, $"the SendMessage of '{body}'");
        }

        var attempt = FidelityContext.UniqueName("attempt-");

        Task<List<Message>> ReceiveAttempt() => Receive(sqs, url, max: 1, attempt: attempt, system: ["ApproximateReceiveCount"]);

        var first = One(await ReceiveAttempt(), "the first receive");
        var started = FidelityTime.StartNew();
        var handle = first.ReceiptHandle;
        Ensure(IsHandle(handle), $"receipt handle was '{handle}'");
        Ensure(first.Body is "group-a-head" or "group-b-head", $"first receive got '{first.Body}'");
        var firstId = MessageId(first.MessageId, "the first receive");
        Ensure(firstId == sentIds[first.Body], $"the first receive of '{first.Body}' did not carry the id SendMessage returned");
        var other = first.Body == "group-a-head" ? "group-b-head" : "group-a-head";

        var replay = One(await ReceiveAttempt(), "the retry inside the window");
        Ensure(replay.MessageId == first.MessageId, "the retry inside the window did not replay the original receive");

        // Late in the window the same attempt id still replays the first receive.
        await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Max(0.0, LateS - started.Elapsed.TotalSeconds)));
        var late = One(await ReceiveAttempt(), "the retry late in the window");
        Ensure(started.Elapsed.TotalSeconds < WindowS, "the late retry was sent after the window");
        Ensure(late.MessageId == first.MessageId,
            $"the retry late in the window returned '{late.Body}', not a replay of the first receive");

        await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Max(0.0, WindowS - started.Elapsed.TotalSeconds)));
        var budget = Budget(ctx, 10.0, 180.0, 60);
        var clock = FidelityTime.StartNew();
        Message later;
        while (true)
        {
            later = One(await ReceiveAttempt(), "the retry after the window");
            if (later.MessageId != first.MessageId)
            {
                break;
            }

            Ensure(clock.Elapsed.TotalSeconds < budget,
                $"the attempt id still replayed '{first.Body}' {started.Elapsed.TotalSeconds:0} s after the first receive");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(later.Body == other, $"the new receive under the old id got '{later.Body}'");
        var laterId = MessageId(later.MessageId, "the new receive after the window");
        Ensure(laterId == sentIds[other], $"the new receive of '{other}' did not carry the id SendMessage returned");
        Ensure(later.Attributes["ApproximateReceiveCount"] == "1",
            $"the other group's head carried {Py.Repr(later.Attributes)}, expected its first receive");

        var again = One(await ReceiveAttempt(), "the retry of the new receive");
        Ensure(again.MessageId == later.MessageId,
            $"the retry right after the new receive returned '{again.Body}', not its replay");
        await Delete(sqs, url, again);
    }
}
