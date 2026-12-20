using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the SQS ports added with the v1.0.4 checks share: the small helpers each check writes again
/// in its own words (a cleanup that tolerates a gone queue, a refusal's code and message, a queue's
/// ARN and depth counters, a redrive policy as <c>json.dumps</c> writes it, polling a reading until
/// it matches).
/// </summary>
public static class SqsFidelity
{
    /// <summary>The codes a deleted queue answers with.</summary>
    public static readonly string[] QueueGone = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];

    /// <summary>A cleanup running <paramref name="undo"/>; only the resource's own not-found codes mean it is gone.</summary>
    public static Func<Task> Teardown(Func<Task> undo, params string[] notFound) => async () =>
    {
        var error = await FidelityContext.CaptureError(undo);
        if (error is not null && !notFound.Contains(error.Code))
        {
            throw error.Exception;
        }
    };

    /// <summary>A cleanup deleting the queue at <paramref name="url"/>, where a gone queue counts as deleted.</summary>
    public static Func<Task> DropQueue(AmazonSQSClient sqs, string url) =>
        Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone);

    /// <summary>The error <paramref name="fn"/> raises; an unexpected success fails the check.</summary>
    public static async Task<AwsError> Error<T>(Func<Task<T>> fn, string? what = null)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is null)
        {
            throw Fail(what ?? $"expected the call to be refused, but it succeeded: {result}");
        }

        return error;
    }

    /// <summary>(Code, Message) of the error <paramref name="fn"/> raises; an unexpected success fails the check.</summary>
    public static async Task<(string? Code, string Message)> Refusal<T>(Func<Task<T>> fn, string? what = null)
        where T : class
    {
        var error = await Error(fn, what);
        return (error.Code, error.Message ?? "");
    }

    /// <summary>The queue's <c>QueueArn</c> attribute.</summary>
    public static async Task<string> QueueArn(AmazonSQSClient sqs, string url) =>
        (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] }))
            .Attributes["QueueArn"];

    /// <summary>(ApproximateNumberOfMessages, ApproximateNumberOfMessagesNotVisible).</summary>
    public static async Task<(string Visible, string InFlight)> Counts(AmazonSQSClient sqs, string url)
    {
        var a = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (a["ApproximateNumberOfMessages"], a["ApproximateNumberOfMessagesNotVisible"]);
    }

    /// <summary><c>json.dumps({"deadLetterTargetArn": arn, "maxReceiveCount": n})</c>, byte for byte.</summary>
    public static string RedrivePolicy(string deadLetterTargetArn, int maxReceiveCount) =>
        $"{{\"deadLetterTargetArn\": \"{deadLetterTargetArn}\", \"maxReceiveCount\": {maxReceiveCount}}}";

    /// <summary>
    /// Read until <paramref name="read"/> answers <paramref name="want"/>, every two seconds, for at most
    /// <paramref name="budgetS"/> seconds; the last reading is named in the failure.
    /// </summary>
    public static async Task<T> Poll<T>(Func<Task<T>> read, T want, string what, double budgetS = 120.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = await read();
            if (EqualityComparer<T>.Default.Equals(got, want))
            {
                return got;
            }

            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"{what}: last read {got}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// <c>_drain(sqs, url, want)</c>: receive (ten at a time, two-second long polls) and delete until
    /// <paramref name="want"/> messages arrived and one more poll comes back empty, for at most 40 s.
    /// </summary>
    public static async Task<List<Message>> Drain(
        AmazonSQSClient sqs, string url, int want, List<string>? attributeNames = null, List<string>? systemAttributeNames = null)
    {
        List<Message> got = [];
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(40))
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
                MessageAttributeNames = attributeNames, MessageSystemAttributeNames = systemAttributeNames,
            })).Messages ?? [];
            if (batch.Count == 0 && got.Count >= want)
            {
                return got;
            }

            foreach (var m in batch)
            {
                got.Add(m);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        throw Fail($"the queue did not settle in 40 s; received {got.Count} of {want}");
    }

    /// <summary>
    /// <c>_collect(sqs, url)</c> / <c>_drain(sqs, url)</c>: every message the queue hands out (with
    /// all its attributes, each deleted once read) until two long polls in a row come back empty
    /// after the first message, in at most twelve polls.
    /// </summary>
    public static async Task<List<Message>> Collect(AmazonSQSClient sqs, string url)
    {
        List<Message> seen = [];
        var empty = 0;
        for (var i = 0; i < 12; i++)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            if (got.Count == 0)
            {
                empty++;
                if (empty == 2 && seen.Count > 0)
                {
                    return seen;
                }

                continue;
            }

            empty = 0;
            foreach (var msg in got)
            {
                seen.Add(msg);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return seen;
    }

    /// <summary>Python's <c>repr()</c> of a list of strings.</summary>
    public static string Repr(IEnumerable<string?> items) => "[" + string.Join(", ", items.Select(i => i is null ? "None" : $"'{i}'")) + "]";
}
