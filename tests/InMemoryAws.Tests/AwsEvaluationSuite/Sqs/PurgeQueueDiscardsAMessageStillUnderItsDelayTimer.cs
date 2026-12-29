// Translated from behavioral/sqs/check_purge_queue_discards_a_message_still_under_its_delay_timer.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.purge-queue-discards-a-message-still-under-its-delay-timer</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class PurgeQueueDiscardsAMessageStillUnderItsDelayTimer
{
    private const string Check = "purge-queue-discards-a-message-still-under-its-delay-timer";
    private const int DelayS = 90;
    private static readonly string[] Counters =
        ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible", "ApproximateNumberOfMessagesDelayed"];

    /// <summary>
    /// PurgeQueue removes a message still hidden by its per-message delay: once the timer would
    /// have ended it is never delivered, while the same message on an unpurged twin queue arrives.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_PurgeQueue.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-timers.html
    /// </summary>
    [Test]
    [DisplayName("sqs.purge-queue-discards-a-message-still-under-its-delay-timer")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var purgedName = FidelityContext.UniqueName("sim2real-purgedelay-");
        var twinName = FidelityContext.UniqueName("sim2real-delaytwin-");

        var purged = await Create(ctx, sqs, purgedName, Check);
        var twin = await Create(ctx, sqs, twinName, Check);
        Ensure(purged.EndsWith($"/{ctx.Account}/{purgedName}", StringComparison.Ordinal), "the purged queue URL does not end with the account and the queue name sent");
        Ensure(twin.EndsWith($"/{ctx.Account}/{twinName}", StringComparison.Ordinal), "the twin queue URL does not end with the account and the queue name sent");

        const string body = "held by its own delay timer";
        // The purged queue's copy is sent first, so its timer ends before the twin's.
        var sentPurged = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = purged, MessageBody = body, DelaySeconds = DelayS });
        var sentTwin = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = twin, MessageBody = body, DelaySeconds = DelayS });
        foreach (var sent in new[] { sentPurged, sentTwin })
        {
            Ensure(FullMatch(Uuid, sent.MessageId), $"MessageId '{sent.MessageId}' is no UUID");
        }

        await PollCounters(ctx, sqs, purged, ["0", "0", "1"], "before the purge, the delayed message");

        await sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = purged });

        var arrived = await ReceiveOne(ctx, sqs, twin, DelayS + 90.0);
        Ensure(arrived.Body == body, $"the twin queue delivered body '{arrived.Body}'");
        Ensure(arrived.MessageId == sentTwin.MessageId, "the twin queue delivered a message other than the one sent to it");

        // The purged copy's timer ended before the twin's copy arrived.
        var late = await Receive(sqs, purged, max: 10, wait: 10);
        Ensure(late.Count == 0, $"the purged queue delivered {Bodies(late)} after its delay timer ended");
        await PollCounters(ctx, sqs, purged, ["0", "0", "0"], "after the purge, the purged queue");

        const string fresh = "sent once the purge had finished";
        var sentFresh = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = purged, MessageBody = fresh });
        var after = await ReceiveOne(ctx, sqs, purged, 60.0);
        Ensure((after.Body, after.MessageId) == (fresh, sentFresh.MessageId),
            $"the purged queue delivered '{after.Body}' instead of the message sent after the purge");
    }

    /// <summary>Poll the three message counters (visible, in flight, delayed) until they read <paramref name="want"/>; fail on timeout.</summary>
    private static async Task PollCounters(FidelityContext ctx, AmazonSQSClient sqs, string url, string[] want, string what)
    {
        var budget = Budget(ctx, 5.0, 90.0, 30.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var attrs = await Attributes(sqs, url, Counters);
            var got = Counters.Select(c => attrs.GetValueOrDefault(c)).ToList();
            if (got.SequenceEqual(want))
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{what}: counters {SqsFidelity.Repr(Counters)} stayed {SqsFidelity.Repr(got)}, expected {SqsFidelity.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Long-poll until one message arrives; fail when <paramref name="budgetS"/> runs out first.</summary>
    private static async Task<Message> ReceiveOne(FidelityContext ctx, AmazonSQSClient sqs, string url, double budgetS)
    {
        var budget = Budget(ctx, 5.0, budgetS, 30.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await Receive(sqs, url, max: 1, wait: 20);
            if (got.Count > 0)
            {
                return got[0];
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"no message arrived within {budgetS:0}s");
            }
        }
    }
}
