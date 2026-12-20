// Translated from behavioral/sqs/check_purge_queue_succeeds_again_once_its_60_second_cooldown_elapses.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.purge-queue-succeeds-again-once-its-60-second-cooldown-elapses</summary>
[Category("AwsEvaluationSuite")]
public sealed class PurgeQueueSucceedsAgainOnceIts60SecondCooldownElapses
{
    private const string PurgeInProgress = "AWS.SimpleQueueService.PurgeQueueInProgress";
    private const double PurgeCooldownS = 60.0;

    /// <summary>
    /// The PurgeQueueInProgress rejection is a temporary cooldown, not a permanent block: once 60
    /// seconds have elapsed since the first purge, the identical PurgeQueue call succeeds again and
    /// does drain the queue.
    /// </summary>
    [Test]
    [DisplayName("sqs.purge-queue-succeeds-again-once-its-60-second-cooldown-elapses")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.Validation, "a second PurgeQueue within 60 seconds succeeded instead of being rejected with PurgeQueueInProgress")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var queueName = FidelityContext.UniqueName("sim2real-sqs-purgeinprog-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queueName })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "to-be-purged" });
        await PollUntil(() => Visible(sqs, url), n => n >= 1, timeoutS: 15.0);

        var purgeStart = FidelityTime.StartNew();
        await sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = url }); // first purge: positive control -- succeeds
        // Real AWS returns the wire error code prefixed with the service namespace:
        // "AWS.SimpleQueueService.PurgeQueueInProgress". A message sent during the first
        // purge's window may or may not be deleted by that purge, so no message is graded here.
        var (code, message) = await SqsFidelity.Refusal(() => sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = url }),
            "expected the call to be rejected, but it SUCCEEDED");
        Ensure(code == PurgeInProgress, $"expected {PurgeInProgress}, got '{code}'");
        Ensure(message == $"Only one PurgeQueue operation on {queueName} is allowed every 60 seconds.", $"unexpected message: '{message}'");

        // restore: once the cooldown from the FIRST purge has fully elapsed, the identical
        // call must succeed again -- the rejection is time-bound, never a permanent block.
        while (purgeStart.Elapsed.TotalSeconds < PurgeCooldownS)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(5.0, PurgeCooldownS - purgeStart.Elapsed.TotalSeconds)));
        }

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "purged-by-the-restored-call" });
        await PollUntil(() => Visible(sqs, url), n => n >= 1, timeoutS: 15.0);
        var error = await FidelityContext.CaptureError(() => sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = url }));
        if (error is not null)
        {
            throw new FidelityAssertionException(
                $"expected the identical PurgeQueue call to succeed once the {PurgeCooldownS:0}s cooldown elapsed, got '{error.Code}'", error.Exception);
        }

        // effect present: the message queued right before the restored purge must now be
        // gone -- a target that accepts the call but silently no-ops must not pass.
        await PollUntilEmpty(sqs, url, timeoutS: 30.0);
    }

    private static async Task<int> Visible(AmazonSQSClient sqs, string url) =>
        int.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] }))
            .Attributes["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture);

    private static async Task PollUntilEmpty(AmazonSQSClient sqs, string url, double timeoutS = 30.0)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < timeoutS)
        {
            var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            if (messages.Count == 0)
            {
                return;
            }

            foreach (var msg in messages)
            {
                await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle, VisibilityTimeout = 0 });
            }
        }

        throw Fail($"queue still returned messages {timeoutS}s after the restored purge");
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 30.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.StartNew();
        T last = default!;
        while (deadline.Elapsed.TotalSeconds < timeoutS)
        {
            last = await probe();
            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s (last={last})");
    }
}
