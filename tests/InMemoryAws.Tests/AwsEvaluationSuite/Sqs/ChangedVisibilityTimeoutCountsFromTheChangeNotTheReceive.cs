// Translated from behavioral/sqs/check_changed_visibility_timeout_counts_from_the_change_not_the_receive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.changed-visibility-timeout-counts-from-the-change-not-the-receive</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class ChangedVisibilityTimeoutCountsFromTheChangeNotTheReceive
{
    private const string Check = "changed-visibility-timeout-counts-from-the-change-not-the-receive";
    private const int QueueTimeoutS = 600;
    private const int HeldBeforeChangeS = 20;
    private const int NewTimeoutS = 30;
    private const int HoldAfterChangeS = 20;

    /// <summary>
    /// ChangeMessageVisibility's new timeout counts from the call, not from the receive: a message
    /// given 30 s twenty seconds after its receive stays hidden past receive + 30 s and then returns.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ChangeMessageVisibility.html
    /// </summary>
    [Test]
    [DisplayName("sqs.changed-visibility-timeout-counts-from-the-change-not-the-receive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-vtfromcall-");
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = $"{QueueTimeoutS}" });
        var off = PublishedQueueUrlMismatch(ctx, url, name);
        Ensure(off is null, $"CreateQueue returned a QueueUrl not of the queue's form: {off}");

        var sentId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "visibility-from-call" })).MessageId;
        Ensure(FullMatch(Uuid, sentId), $"SendMessage returned a MessageId that is not a UUID: '{sentId}'");
        var clock = FidelityTime.StartNew();
        List<Message> taken = [];
        while (taken.Count == 0)
        {
            Ensure(clock.Elapsed.TotalSeconds < 60, "the sent message was never received");
            taken = await Receive(sqs, url, wait: 5);
        }

        var receivedAt = clock.Elapsed.TotalSeconds;
        Ensure(taken[0].MessageId == sentId, "the receive returned a message the check never sent");
        var handle = taken[0].ReceiptHandle;
        Ensure(IsHandle(handle),
            $"the receive returned a ReceiptHandle that is not a string of 1 to 1024 characters: length {handle?.Length}");

        // Under the queue's own timeout the message stays hidden while the change is pending.
        await StaysHidden(sqs, url, clock, receivedAt + HeldBeforeChangeS,
            $"within {HeldBeforeChangeS}s of a receive under a {QueueTimeoutS}s timeout");
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = NewTimeoutS });
        var changedAt = clock.Elapsed.TotalSeconds;

        // Counted from the receive, the message would be back about 10 s after the change.
        await StaysHidden(sqs, url, clock, changedAt + HoldAfterChangeS,
            $"within {HoldAfterChangeS}s of a change to {NewTimeoutS}s, " +
            "so the new timeout ran from the receive rather than the call");

        // The wait ends long before the queue's own timeout would return an unchanged message.
        var backBy = Math.Min(clock.Elapsed.TotalSeconds + Budget(ctx, 30.0, 120.0, 30), receivedAt + QueueTimeoutS - 60);
        List<Message> again = [];
        while (again.Count == 0)
        {
            Ensure(clock.Elapsed.TotalSeconds < backBy,
                $"the message never returned after its {NewTimeoutS}s timeout from the change, " +
                $"so the change did not replace the queue's {QueueTimeoutS}s timeout");
            again = await Receive(sqs, url, wait: 5);
        }

        Ensure(again[0].MessageId == sentId, "a message the check never sent reappeared");
        await Delete(sqs, url, again[0]);
    }

    /// <summary>Long-poll until the clock reads <paramref name="until"/>; any message handed out fails the check.</summary>
    private static async Task StaysHidden(AmazonSQSClient sqs, string url, FidelityStopwatch clock, double until, string what)
    {
        while (clock.Elapsed.TotalSeconds < until)
        {
            var wait = Math.Max(1, Math.Min(5, (int)(until - clock.Elapsed.TotalSeconds)));
            var msgs = await Receive(sqs, url, wait: wait);
            Ensure(msgs.Count == 0, $"the message was receivable {what}");
        }
    }
}
