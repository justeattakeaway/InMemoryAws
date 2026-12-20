// Translated from behavioral/sqs/check_dead_lettered_message_moves_on_through_a_chained_dead_letter_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.dead-lettered-message-moves-on-through-a-chained-dead-letter-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeadLetteredMessageMovesOnThroughAChainedDeadLetterQueue
{
    private const string Check = "dead-lettered-message-moves-on-through-a-chained-dead-letter-queue";

    /// <summary>
    /// A dead-letter queue with its own redrive policy passes an exhausted message on to the next
    /// queue: the message reaches the end of the chain intact, naming the last queue it left.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.dead-lettered-message-moves-on-through-a-chained-dead-letter-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var (lastUrl, lastArn) = await Queue(ctx, sqs, "last", []);
        var (middleUrl, middleArn) = await Queue(ctx, sqs, "middle", Redrive(lastArn));
        var (firstUrl, _) = await Queue(ctx, sqs, "first", Redrive(middleArn));

        var body = $"poison work item {Guid.NewGuid():N}";
        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = firstUrl, MessageBody = body })).MessageId;

        var fromFirst = await Exhaust(sqs, firstUrl);
        Ensure(fromFirst.ToHashSet().SetEquals([sent]),
            $"the first queue must hand out only its one message before moving it on: received {SqsFidelity.Repr(fromFirst)}, sent '{sent}'");
        var fromMiddle = await Exhaust(sqs, middleUrl);
        Ensure(fromMiddle.ToHashSet().SetEquals([sent]),
            $"the middle dead-letter queue must hold only the moved message before passing it on: received {SqsFidelity.Repr(fromMiddle)}");

        List<Message> arrived = [];
        var deadline = FidelityTime.StartNew();
        while (arrived.Count == 0 && deadline.Elapsed < TimeSpan.FromSeconds(60))
        {
            arrived = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = lastUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageSystemAttributeNames = ["DeadLetterQueueSourceArn"],
            })).Messages ?? [];
        }

        var got = arrived.Select(m => (m.MessageId, m.Body, m.Attributes?.GetValueOrDefault("DeadLetterQueueSourceArn"))).ToList();
        Ensure(got.SequenceEqual([(sent, body, (string?)middleArn)]),
            "the end of the chain must hold the original message with its MessageId and body, naming " +
            $"the middle queue as its source: got [{string.Join(", ", got)}]");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = lastUrl, ReceiptHandle = arrived[0].ReceiptHandle });

        foreach (var (label, url) in new[] { ("first", firstUrl), ("middle", middleUrl), ("last", lastUrl) })
        {
            var left = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            Ensure(left.Count == 0, $"the {label} queue still holds {SqsFidelity.Repr(left.Select(m => m.Body))}");
        }
    }

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string label, Dictionary<string, string> attributes)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName($"sim2real-chain-{label}-"), Attributes = attributes, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));
        return (url, await SqsFidelity.QueueArn(sqs, url));
    }

    private static Dictionary<string, string> Redrive(string targetArn) => new() { ["RedrivePolicy"] = SqsFidelity.RedrivePolicy(targetArn, 1) };

    /// <summary>
    /// Receive with no visibility hold until the queue has handed out and then lost its message.
    /// Returns the MessageIds received; each receive counts toward the queue's maxReceiveCount.
    /// </summary>
    private static async Task<List<string>> Exhaust(AmazonSQSClient sqs, string url, double budgetS = 90.0)
    {
        List<string> ids = [];
        var quiet = 0;
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < budgetS && quiet < 2)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = 0,
            })).Messages ?? [];
            ids.AddRange(got.Select(m => m.MessageId));
            quiet = got.Count == 0 && ids.Count > 0 ? quiet + 1 : 0;
        }

        return ids;
    }
}
