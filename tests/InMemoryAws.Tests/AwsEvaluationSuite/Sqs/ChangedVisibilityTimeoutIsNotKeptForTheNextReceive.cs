// Translated from behavioral/sqs/check_changed_visibility_timeout_is_not_kept_for_the_next_receive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.changed-visibility-timeout-is-not-kept-for-the-next-receive</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class ChangedVisibilityTimeoutIsNotKeptForTheNextReceive
{
    private const string Check = "changed-visibility-timeout-is-not-kept-for-the-next-receive";
    private const int QueueTimeoutS = 10;
    private const int LongChangeS = 900;

    /// <summary>
    /// A timeout set by ChangeMessageVisibility applies to that receive only: the next receive hides
    /// the message for the queue's VisibilityTimeout again, not for the last value the message was given.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ChangeMessageVisibility.html
    /// </summary>
    [Test]
    [DisplayName("sqs.changed-visibility-timeout-is-not-kept-for-the-next-receive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-vtrevert-");
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = $"{QueueTimeoutS}" });
        var off = PublishedQueueUrlMismatch(ctx, url, name);
        Ensure(off is null, $"CreateQueue returned a QueueUrl not of the queue's form: {off}");

        var budget = Math.Max(30.0, Math.Min(120.0, (ctx.TimeLeftSeconds - 60) / 3));

        var sentId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "visibility-revert" })).MessageId;
        Ensure(FullMatch(Uuid, sentId), $"SendMessage returned a MessageId that is not a UUID: '{sentId}'");
        var first = await Take(sqs, url, budget);
        Ensure(first.MessageId == sentId, "the first receive returned a message the check never sent");
        var handle = first.ReceiptHandle;
        Ensure(IsHandle(handle),
            $"the first receive returned a ReceiptHandle that is not a string of 1 to 1024 characters: length {handle?.Length}");

        // Lengthen this receive's window, then release it; neither value belongs to the message.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = LongChangeS });
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = 0 });
        var second = await Take(sqs, url, budget);
        Ensure(second.MessageId == sentId, "the released message did not come back");

        // Hidden right after the second receive: the last value set, 0, was not kept.
        var early = await Receive(sqs, url, wait: 2);
        Ensure(early.Count == 0,
            $"the message was receivable again right after its second receive; got {early.Count} message(s) " +
            $"instead of a {QueueTimeoutS}s hide from the queue's VisibilityTimeout");

        // Back after the queue's window, long before the 900 s once set on the first receive.
        var third = await Take(sqs, url, budget);
        Ensure(third.MessageId == sentId, "a message the check never sent reappeared");
        var count = Count(third);
        Ensure(count >= 3, $"the third delivery reports ApproximateReceiveCount {count}, expected at least 3");
        await Delete(sqs, url, third);
    }

    /// <summary>The first message a long-polling receive (no per-call timeout) hands out within <paramref name="budgetS"/>.</summary>
    private static async Task<Message> Take(AmazonSQSClient sqs, string url, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var msgs = await Receive(sqs, url, wait: 2, system: ["ApproximateReceiveCount"]);
            if (msgs.Count > 0)
            {
                return msgs[0];
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no message became receivable within {budgetS:0}s");
            }
        }
    }
}
