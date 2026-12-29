// Translated from behavioral/sqs/check_long_poll_in_progress_receives_a_message_released_by_a_zero_visibility_change.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.long-poll-in-progress-receives-a-message-released-by-a-zero-visibility-change</summary>
[Category("AwsEvaluationSuite")]
public sealed class LongPollInProgressReceivesAMessageReleasedByAZeroVisibilityChange
{
    private const string Check = "long-poll-in-progress-receives-a-message-released-by-a-zero-visibility-change";
    // Far longer than the long poll, so only the visibility change can hand the message back in time.
    private const int HiddenS = 600;
    private const int WaitS = 20;

    /// <summary>
    /// A long poll already waiting on a queue whose only message is in flight returns that message
    /// once another caller sets its visibility to 0, as a second delivery with a new receipt handle,
    /// long before the message's own visibility timeout would have ended.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-short-and-long-polling.html
    /// </summary>
    [Test]
    [DisplayName("sqs.long-poll-in-progress-receives-a-message-released-by-a-zero-visibility-change")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var poller = ctx.Client();
        var name = FidelityContext.UniqueName("sim2real-behav-lpcmv-");
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = $"{HiddenS}" });
        UrlOk(ctx, url, name);

        var body = $"released-early:{name}";
        var sentId = IdOk((await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId);

        List<Message> first = [];
        for (var i = 0; i < 5 && first.Count == 0; i++)
        {
            first = await Receive(sqs, url, wait: 5, system: ["ApproximateReceiveCount"]);
        }

        Ensure(first.Select(m => m.MessageId).SequenceEqual([sentId]), $"the first receive returned {Bodies(first)}");
        var held = first[0];
        HandleOk(held.ReceiptHandle);

        List<Message> got;
        using (ctx.Concurrently())
        {
            var waiting = FidelityTime.Run(() => Receive(poller, url, max: 1, wait: WaitS, system: ["ApproximateReceiveCount"]));
            // fixed-wait: lets the long poll reach the service before the release is sent.
            await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
            await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = held.ReceiptHandle, VisibilityTimeout = 0 });
            Ensure(await FidelityTime.WaitAsync(waiting, TimeSpan.FromSeconds(WaitS + 45)), $"the long poll did not return within {WaitS + 45}s");
            got = await waiting;
        }

        Ensure(got.Select(m => m.MessageId).SequenceEqual([sentId]),
            $"the waiting long poll returned {SqsFidelity.Repr(got.Select(m => m.MessageId))}, expected the released " +
            $"message within its {WaitS}s wait");
        var again = got[0];
        HandleOk(again.ReceiptHandle);
        Ensure(again.Body == body, $"the released message came back as '{again.Body}'");
        Ensure(again.ReceiptHandle != held.ReceiptHandle, "the second delivery reused the first delivery's receipt handle");
        Ensure(Count(again) >= 2,
            $"the second delivery reports ApproximateReceiveCount '{again.Attributes["ApproximateReceiveCount"]}', expected at least 2");
        await Delete(sqs, url, again);
    }
}
