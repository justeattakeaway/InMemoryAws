// Translated from behavioral/sqs/check_queue_url_with_an_extra_path_segment_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.queue-url-with-an-extra-path-segment-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueueUrlWithAnExtraPathSegmentRejected
{
    private const string Missing = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// A queue URL, or "&lt;account&gt;/&lt;name&gt;" path, with one more path segment names no queue:
    /// SendMessage is refused with NonExistentQueue and nothing lands, while the slashed URL sends.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-url-with-an-extra-path-segment-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-extraseg-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = "extra-path-segment" } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var exact = (Missing, "The specified queue does not exist.");

        var got = await Refusal(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url + "/inbound", MessageBody = "refused one" }));
        Ensure(got == exact, $"the URL with an extra segment was answered {got}");
        got = await Refusal(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = $"{ctx.Account}/{name}/inbound", MessageBody = "refused two" }));
        Ensure(got == exact, $"the relative path with an extra segment was answered {got}");

        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url + "/", MessageBody = "accepted control" })).MessageId;
        var (latency, first) = await Latency(() => Bodies(sqs, url));
        Ensure(first.Count == 1 && first[0].MessageId == sent && first[0].Body == "accepted control",
            $"the queue held {Show(first)}, only the control was sent");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = first[0].ReceiptHandle });

        var late = await AbsentFor(() => Bodies(sqs, url), latency);
        Ensure(late.Count == 0, $"refused sends surfaced later: [{string.Join(", ", late.Select(m => $"'{m.Body}'"))}]");
        var depth = await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] });
        Ensure(depth.Attributes["ApproximateNumberOfMessages"] == "0",
            $"the queue reports messages after the refusals: ApproximateNumberOfMessages={depth.Attributes["ApproximateNumberOfMessages"]}");
    }

    private static string Show(List<Message> messages) =>
        "[" + string.Join(", ", messages.Select(m => $"('{m.MessageId}', '{m.Body}')")) + "]";

    /// <summary>(code, message) the call is refused with; a call that succeeds raises instead.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the call was expected to be refused but returned {answer}");
    }

    private static async Task<List<Message>> Bodies(AmazonSQSClient sqs, string url)
    {
        var reply = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        return reply.Messages ?? [];
    }

    /// <summary>(seconds, result) until observe() first returns something non-empty.</summary>
    private static async Task<(TimeSpan Latency, List<Message> Result)> Latency(Func<Task<List<Message>>> observe, double budgetSeconds = 60.0, double pollSeconds = 1.0)
    {
        var start = FidelityTime.StartNew();
        while (true)
        {
            var result = await observe();
            if (result.Count > 0)
            {
                return (start.Elapsed, result);
            }

            if (start.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"the control message did not arrive within {budgetSeconds}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pollSeconds));
        }
    }

    /// <summary>Everything observe() returned over max(floor, factor * latency) seconds.</summary>
    private static async Task<List<Message>> AbsentFor(Func<Task<List<Message>>> observe, TimeSpan latency, double factor = 3.0, double floorSeconds = 10.0, double pollSeconds = 1.0)
    {
        var window = TimeSpan.FromSeconds(Math.Max(floorSeconds, factor * latency.TotalSeconds));
        var start = FidelityTime.StartNew();
        List<Message> seen = [];
        while (true)
        {
            seen.AddRange(await observe());
            if (start.Elapsed >= window)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pollSeconds));
        }
    }
}
