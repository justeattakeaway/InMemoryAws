// Translated from behavioral/sqs/check_delayed_message_sent_timestamp_is_the_send_time_and_first_receive_follows_the_timer.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delayed-message-sent-timestamp-is-the-send-time-and-first-receive-follows-the-timer</summary>
[Category("AwsEvaluationSuite")]
public sealed class DelayedMessageSentTimestampIsTheSendTimeAndFirstReceiveFollowsTheTimer
{
    private const string Check = "delayed-message-sent-timestamp-is-the-send-time-and-first-receive-follows-the-timer";
    private const int TimerS = 15;
    private const long SlackMs = 5000;
    private const long RoundingMs = 1000;
    private static readonly List<string> Four = ["SenderId", "SentTimestamp", "ApproximateReceiveCount", "ApproximateFirstReceiveTimestamp"];
    private const string NoQueue = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// A message timer holds the message back, yet SentTimestamp stays the send time and the first
    /// receive lands after the timer; naming the four attributes returns exactly those four.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ReceiveMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.delayed-message-sent-timestamp-is-the-send-time-and-first-receive-follows-the-timer")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        // sts:GetCallerIdentity's UserId: the stand-in IAM user id of the "test" credentials.
        var caller = ctx.Cloud.CurrentUserId;
        var name = FidelityContext.UniqueName("sim2real-timer-attrs-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["VisibilityTimeout"] = "60" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), NoQueue));

        var body = $"timed-{name}";
        var beforeSend = NowMs();
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, DelaySeconds = TimerS });
        var afterSend = NowMs();

        var (msg, firstReturned) = await Take(sqs, url, body, budgetS: 90);
        var attrs = msg.Attributes ?? [];
        Ensure(attrs.Keys.Order(StringComparer.Ordinal).SequenceEqual(Four.Order(StringComparer.Ordinal)),
            $"naming {SqsFidelity.Repr(Four.Order(StringComparer.Ordinal))} returned attribute keys {SqsFidelity.Repr(attrs.Keys.Order(StringComparer.Ordinal))}");
        Ensure(attrs["ApproximateReceiveCount"] == "1", $"first receive reported ApproximateReceiveCount '{attrs["ApproximateReceiveCount"]}'");
        Ensure(attrs["SenderId"] == caller, $"SenderId has length {attrs["SenderId"].Length}, does not equal the caller's UserId");
        var sent = long.Parse(attrs["SentTimestamp"], System.Globalization.CultureInfo.InvariantCulture);
        var first = long.Parse(attrs["ApproximateFirstReceiveTimestamp"], System.Globalization.CultureInfo.InvariantCulture);
        Ensure(beforeSend - SlackMs <= sent && sent <= afterSend + SlackMs,
            $"SentTimestamp {sent} is not the send time [{beforeSend}, {afterSend}] within {SlackMs} ms; a {TimerS}s timer must not move it");
        // Both are server timestamps; only millisecond rounding separates them from the timer.
        Ensure(first - sent >= (TimerS * 1000) - RoundingMs,
            $"first receive {first} came {first - sent} ms after SentTimestamp {sent}, inside the {TimerS}s timer");
        Ensure(first <= firstReturned + SlackMs, $"ApproximateFirstReceiveTimestamp {first} is after the receive returned at {firstReturned}");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle, VisibilityTimeout = 0 });
        var (again, _) = await Take(sqs, url, body, budgetS: 60);
        var redo = again.Attributes ?? [];
        Ensure(redo.Keys.Order(StringComparer.Ordinal).SequenceEqual(Four.Order(StringComparer.Ordinal)),
            $"second receive returned keys {SqsFidelity.Repr(redo.Keys.Order(StringComparer.Ordinal))}");
        Ensure(redo["ApproximateReceiveCount"] == "2", $"second receive reported ApproximateReceiveCount '{redo["ApproximateReceiveCount"]}'");
        Ensure(long.Parse(redo["ApproximateFirstReceiveTimestamp"], System.Globalization.CultureInfo.InvariantCulture) == first,
            $"ApproximateFirstReceiveTimestamp moved from {first} to {redo["ApproximateFirstReceiveTimestamp"]} on redelivery");
        Ensure(long.Parse(redo["SentTimestamp"], System.Globalization.CultureInfo.InvariantCulture) == sent,
            $"SentTimestamp moved from {sent} to {redo["SentTimestamp"]} on redelivery");
        Ensure(again.MessageId == msg.MessageId, "the redelivered message has a different MessageId");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = again.ReceiptHandle });
    }

    private static long NowMs() => FidelityTime.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>Long-poll for the message carrying <paramref name="body"/>; return (message, ms when the call returned).</summary>
    private static async Task<(Message Message, long ReturnedMs)> Take(AmazonSQSClient sqs, string url, string body, double budgetS)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < budgetS)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20, MessageSystemAttributeNames = Four,
            })).Messages ?? [];
            var returnedMs = NowMs();
            foreach (var m in got)
            {
                if (m.Body == body)
                {
                    return (m, returnedMs);
                }

                throw Fail($"the queue held an unexpected body '{m.Body}'");
            }
        }

        throw Fail($"no message with body '{body}' arrived within {budgetS}s");
    }
}
