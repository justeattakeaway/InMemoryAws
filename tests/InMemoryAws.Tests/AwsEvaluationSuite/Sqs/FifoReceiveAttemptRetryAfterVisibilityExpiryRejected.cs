// Translated from behavioral/sqs/check_fifo_receive_attempt_retry_after_visibility_expiry_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-attempt-retry-after-visibility-expiry-rejected</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class FifoReceiveAttemptRetryAfterVisibilityExpiryRejected
{
    private const string Check = "fifo-receive-attempt-retry-after-visibility-expiry-rejected";
    private const int HideS = 6;

    /// <summary>
    /// A FIFO ReceiveRequestAttemptId replays its receive only while the batch is invisible: once
    /// the visibility timeout lapses the retry is refused, and the message is received afresh with
    /// a new receipt handle and a higher receive count.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ReceiveMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-attempt-retry-after-visibility-expiry-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-attvis-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new()
        {
            ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true", ["VisibilityTimeout"] = "600",
        });
        Ensure(new Uri(url).AbsolutePath == $"/{ctx.Account}/{name}", $"CreateQueue answered the URL '{url}'");

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "lone-message", MessageGroupId = "jobs" });
        var sentId = MessageId(sent.MessageId, "the SendMessage response");

        var attempt = FidelityContext.UniqueName("attempt-");

        Task<List<Message>> ReceiveAttempt() => Receive(sqs, url, max: 1, visibility: HideS, attempt: attempt, system: ["ApproximateReceiveCount"]);

        var first = One(await ReceiveAttempt(), "the first receive");
        Ensure(MessageId(first.MessageId, "the first receive") == sentId, "the first receive did not carry the id SendMessage returned");
        var handle = first.ReceiptHandle;
        Ensure(IsHandle(handle), $"receipt handle was '{handle}'");
        Ensure(first.Attributes["ApproximateReceiveCount"] == "1", $"the first receive carried {Py.Repr(first.Attributes)}");

        var replay = One(await ReceiveAttempt(), "the identical retry inside the visibility timeout");
        var replayedAt = FidelityTime.StartNew();
        Ensure(replay.MessageId == first.MessageId,
            "the identical retry inside the visibility timeout did not replay the original receive");

        // Wait until the timeout the retry restarted has run out and the queue counts the message
        // as visible again.
        var budget = Budget(ctx, 10.0, 120.0, 60);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var visible = (await Attributes(sqs, url, "ApproximateNumberOfMessages"))["ApproximateNumberOfMessages"];
            if (visible == "1" && replayedAt.Elapsed.TotalSeconds > HideS + 1)
            {
                break;
            }

            Ensure(clock.Elapsed.TotalSeconds < budget,
                $"the message never became visible again; ApproximateNumberOfMessages='{visible}'");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var got = await SqsFidelity.Refusal(ReceiveAttempt, "expected the retry to be refused, but it succeeded");
        var want = AttemptRefused(attempt);
        Ensure(got == want, $"the retry after the visibility timeout answered {got}, expected {want}");

        var fresh = One(await Receive(sqs, url, max: 1, wait: 5, attempt: FidelityContext.UniqueName("attempt-"), system: ["ApproximateReceiveCount"]),
            "a receive under a new attempt id");
        Ensure(fresh.MessageId == first.MessageId,
            $"the new attempt got '{fresh.Body}', not the message whose visibility lapsed");
        Ensure(fresh.ReceiptHandle != handle && fresh.ReceiptHandle != replay.ReceiptHandle,
            "the fresh receive reused an expired receipt handle");
        var count = Count(fresh);
        Ensure(count >= 2, $"the fresh receive carried receive count {count}, expected a redelivery");
        await Delete(sqs, url, fresh);
    }
}
