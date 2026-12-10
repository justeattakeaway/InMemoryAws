// Translated from behavioral/sqs/check_empty_binary_trace_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.empty-binary-trace-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class EmptyBinaryTraceHeaderRejected
{
    private const string Refused = "Message system attribute 'AWSTraceHeader' must contain a non-empty value of type 'Binary'.";

    /// <summary>
    /// SendMessage refuses an AWSTraceHeader typed Binary with an empty BinaryValue and enqueues
    /// nothing, while the same header with one byte of value is accepted and delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_MessageSystemAttributeValue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.empty-binary-trace-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sqs-trbin-"),
            Tags = new() { ["sim2real"] = "trace-header-empty-binary" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        Task<SendMessageResponse> Send(string body, byte[] value) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url,
            MessageBody = body,
            MessageSystemAttributes = new()
            {
                ["AWSTraceHeader"] = new MessageSystemAttributeValue { DataType = "Binary", BinaryValue = new MemoryStream(value) },
            },
        });

        var (code, message) = await Refusal(() => Send("empty binary header", []));
        Ensure(code == "InvalidParameterValue" && message == Refused,
            $"empty Binary AWSTraceHeader answered '{code}' '{message}'");

        var accepted = await Send("one byte binary header", [0x01]);
        Ensure(!string.IsNullOrEmpty(accepted.MessageId), $"the one-byte neighbour was not enqueued: {accepted}");

        var (latency, first) = await Latency(() => Receive(sqs, url));
        var late = await AbsentFor(() => Receive(sqs, url), latency);
        var bodies = first.Concat(late).Order(StringComparer.Ordinal).ToList();
        Ensure(bodies.SequenceEqual(["one byte binary header"]),
            $"the queue delivered [{string.Join(", ", bodies.Select(b => $"'{b}'"))}]; only the one-byte neighbour was accepted");
    }

    /// <summary>Bodies of one receive, each deleted once read.</summary>
    private static async Task<List<string>> Receive(AmazonSQSClient sqs, string url)
    {
        List<string> got = [];
        foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            got.Add(msg.Body);
        }

        return got;
    }

    /// <summary>(Code, Message) of the error call raises; a success raises AssertionError.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code, error.Message ?? "");
        }

        throw Fail($"the send was accepted instead of refused: {result}");
    }

    /// <summary>(seconds, result) until observe() first returns something truthy.</summary>
    private static async Task<(TimeSpan Latency, List<string> Result)> Latency(Func<Task<List<string>>> observe, double budgetSeconds = 60.0, double pollSeconds = 1.0)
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
                throw Fail($"the accepted neighbour never arrived in {budgetSeconds}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pollSeconds));
        }
    }

    /// <summary>Everything observe() returned over max(floor, factor * latency) seconds.</summary>
    private static async Task<List<string>> AbsentFor(Func<Task<List<string>>> observe, TimeSpan latency, double factor = 3.0, double floorSeconds = 10.0, double pollSeconds = 1.0)
    {
        var window = TimeSpan.FromSeconds(Math.Max(floorSeconds, factor * latency.TotalSeconds));
        var start = FidelityTime.StartNew();
        List<string> seen = [];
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
