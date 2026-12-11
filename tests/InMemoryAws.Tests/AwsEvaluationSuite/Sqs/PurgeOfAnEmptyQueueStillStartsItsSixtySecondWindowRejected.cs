// Translated from behavioral/sqs/check_purge_of_an_empty_queue_still_starts_its_sixty_second_window_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.purge-of-an-empty-queue-still-starts-its-sixty-second-window-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PurgeOfAnEmptyQueueStillStartsItsSixtySecondWindowRejected
{
    private const string Check = "purge-of-an-empty-queue-still-starts-its-sixty-second-window-rejected";
    private const string InProgress = "AWS.SimpleQueueService.PurgeQueueInProgress";

    /// <summary>
    /// Purging an empty queue still opens that queue's 60-second purge window, whatever its size:
    /// a second purge of it is refused, while another queue's purge in the same window succeeds.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_PurgeQueue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.purge-of-an-empty-queue-still-starts-its-sixty-second-window-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.Validation, "a second PurgeQueue within 60 seconds succeeded instead of being rejected with PurgeQueueInProgress")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var emptyUrl = await NewQueue(ctx, sqs, "sim2real-sqs-purgeempty-");
        var twinUrl = await NewQueue(ctx, sqs, "sim2real-sqs-purgetwin-");

        // The twin holds one visible and one in-flight message for its own purge to remove.
        foreach (var body in new[] { "kept-visible", "held-in-flight" })
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = twinUrl, MessageBody = body });
        }

        await PollCounts(sqs, twinUrl, ("2", "0"), 60.0);
        var held = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = twinUrl, MaxNumberOfMessages = 1, WaitTimeSeconds = 20, VisibilityTimeout = 600,
        })).Messages ?? [];
        Ensure(held.Count == 1, $"the twin's long poll returned {held.Count} messages, expected 1");
        await PollCounts(sqs, twinUrl, ("1", "1"), 60.0);

        var emptyCounts = await Counts(sqs, emptyUrl);
        Ensure(emptyCounts == ("0", "0"),
            $"the queue to purge was expected empty, its counters read {emptyCounts}");
        await sqs.PurgeQueueAsync(emptyUrl);

        // Legal neighbour: a queue with no purge in its own window is purged at once.
        await sqs.PurgeQueueAsync(twinUrl);

        var error = await FidelityContext.CaptureError(() => sqs.PurgeQueueAsync(emptyUrl));
        if (error is null)
        {
            throw Fail("expected the call to be refused, but it succeeded");
        }

        var (code, message) = (error.Code, error.Message ?? "");
        Ensure(code == InProgress, $"a second purge of the purged empty queue answered '{code}': '{message}'");
        // The message names the queue between these two fixed parts.
        Ensure(message.StartsWith("Only one PurgeQueue operation on ", StringComparison.Ordinal)
            && message.EndsWith(" is allowed every 60 seconds.", StringComparison.Ordinal),
            $"a second purge of the purged empty queue answered '{code}' with message '{message}'");

        // The twin's purge removed its visible and its in-flight message within the documented minute.
        await PollCounts(sqs, twinUrl, ("0", "0"), 90.0);
        var after = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = twinUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        Ensure(after.Count == 0, $"the purged twin still delivered [{string.Join(", ", after.Select(m => $"'{m.Body}'"))}]");
    }

    private static async Task<string> NewQueue(FidelityContext ctx, AmazonSQSClient sqs, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        return url;
    }

    /// <summary>(visible, in flight) as the queue's approximate counters report them.</summary>
    private static async Task<(string, string)> Counts(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
    }

    /// <summary>Read the counters until they equal want; raise quoting the last read otherwise.</summary>
    private static async Task PollCounts(AmazonSQSClient sqs, string url, (string, string) want, double budgetSeconds)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = await Counts(sqs, url);
            if (got == want)
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"queue counters (visible, in flight) stayed {got}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
