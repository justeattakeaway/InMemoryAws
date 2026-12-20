// Translated from behavioral/sqs/check_chained_dead_letter_queues_carry_a_message_through_both_hops.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.chained-dead-letter-queues-carry-a-message-through-both-hops</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class ChainedDeadLetterQueuesCarryAMessageThroughBothHops
{
    private const string Check = "chained-dead-letter-queues-carry-a-message-through-both-hops";
    private const string Body = "parcel scan failed twice";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A dead-letter queue that has its own redrive policy passes an exhausted message on to the
    /// next queue, which receives the same message naming the middle queue as its source.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.chained-dead-letter-queues-carry-a-message-through-both-hops")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var (lastUrl, lastArn) = await Queue(ctx, sqs, "sim2real-dlqch-last-");
        var (midUrl, midArn) = await Queue(ctx, sqs, "sim2real-dlqch-mid-", lastArn);
        var (headUrl, _) = await Queue(ctx, sqs, "sim2real-dlqch-head-", midArn);

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = headUrl, MessageBody = Body });
        Ensure(sent.MessageId is not null && Uuid().IsMatch(sent.MessageId), $"SendMessage returned MessageId '{sent.MessageId}', not a UUID");
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = headUrl, WaitTimeSeconds = 5, VisibilityTimeout = 0 })).Messages ?? [];
        Ensure(got.Select(m => m.MessageId).SequenceEqual([sent.MessageId]),
            $"first receive on the head queue returned {got.Count} message(s), expected the one sent");

        async Task<(string, string)> Hop(string srcUrl, string dstUrl)
        {
            await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, WaitTimeSeconds = 2, VisibilityTimeout = 0 });
            return await SqsFidelity.Counts(sqs, dstUrl);
        }

        await Poll(ctx, async () => await Hop(headUrl, midUrl) != ("0", "0"), true, "message reaching the middle");
        await Poll(ctx, () => Hop(midUrl, lastUrl), ("1", "0"), "last queue (visible, in flight)");
        await Poll(ctx, () => SqsFidelity.Counts(sqs, headUrl), ("0", "0"), "head queue after both hops");
        await Poll(ctx, () => SqsFidelity.Counts(sqs, midUrl), ("0", "0"), "middle queue after both hops");

        var output = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = lastUrl, WaitTimeSeconds = 5, MessageSystemAttributeNames = ["All"],
        })).Messages ?? [];
        Ensure(output.Count == 1, $"last queue returned {output.Count} message(s), expected 1");
        var msg = output[0];
        Ensure(msg.Body == Body, $"last queue body '{msg.Body}', sent '{Body}'");
        Ensure(msg.MessageId == sent.MessageId, $"last queue MessageId differs from the one SendMessage returned ('{msg.MessageId}')");
        var source = msg.Attributes?.GetValueOrDefault("DeadLetterQueueSourceArn");
        Ensure(source == midArn, $"DeadLetterQueueSourceArn is '{source}', expected the middle queue '{midArn}'");

        List<string> listed = [];
        await foreach (var page in sqs.Paginators.ListDeadLetterSourceQueues(new ListDeadLetterSourceQueuesRequest { QueueUrl = lastUrl }).Responses)
        {
            listed.AddRange(page.QueueUrls ?? []);
        }

        Ensure(listed.SequenceEqual([midUrl]), $"last queue lists {listed.Count} source queue(s), expected the middle");

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = lastUrl, ReceiptHandle = msg.ReceiptHandle });
        await Poll(ctx, () => SqsFidelity.Counts(sqs, lastUrl), ("0", "0"), "last queue after the delete");
    }

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string prefix, string? dlqArn = null)
    {
        var attrs = new Dictionary<string, string>();
        if (dlqArn is not null)
        {
            attrs["RedrivePolicy"] = SqsFidelity.RedrivePolicy(dlqArn, 1);
        }

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName(prefix), Attributes = attrs, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));
        return (url, await SqsFidelity.QueueArn(sqs, url));
    }

    private static Task<T> Poll<T>(FidelityContext ctx, Func<Task<T>> read, T want, string what, double budgetS = 120.0) =>
        SqsFidelity.Poll(read, want, what, Math.Min(budgetS, Math.Max(ctx.TimeLeftSeconds - 30, 5)));
}
