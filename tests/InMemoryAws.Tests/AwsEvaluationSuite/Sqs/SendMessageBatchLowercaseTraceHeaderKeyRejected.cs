// Translated from behavioral/sqs/check_send_message_batch_lowercase_trace_header_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-lowercase-trace-header-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchLowercaseTraceHeaderKeyRejected
{
    private const string Header = "Root=1-6a1b2c3d-0123456789abcdef01234567;Parent=0a1b2c3d4e5f6071;Sampled=0";

    /// <summary>
    /// System attribute names are case-sensitive: in one SendMessageBatch the entry keyed
    /// 'awstraceheader' fails alone as a sender fault and is never enqueued, while its neighbour keyed
    /// 'AWSTraceHeader' is delivered with that header.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-lowercase-trace-header-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sqs-trace-"), Tags = new() { ["sim2real"] = "sqs-trace-key-case" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        MessageSystemAttributeValue Value() => new() { DataType = "String", StringValue = Header };
        var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "exact", MessageBody = "sim2real-exact-case", MessageSystemAttributes = new() { ["AWSTraceHeader"] = Value() } },
                new() { Id = "lower", MessageBody = "sim2real-lower-case", MessageSystemAttributes = new() { ["awstraceheader"] = Value() } },
            ],
        });
        var ok = (output.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ok.SequenceEqual(["exact"]), $"only the 'AWSTraceHeader' entry may succeed, Successful ids were [{string.Join(", ", ok)}]");
        var failed = (output.Failed ?? []).Select(e => (e.Id, e.Code, e.Message, e.SenderFault)).ToList();
        var want = new List<(string, string, string, bool?)> { ("lower", "InvalidParameterValue", "Message system attribute name 'awstraceheader' is invalid.", true) };
        Ensure(failed.SequenceEqual(want),
            $"the lowercase-keyed entry must fail alone as [{string.Join(", ", want)}], got [{string.Join(", ", failed)}]");

        var (latency, got) = await Drain(sqs, url, ["sim2real-exact-case"]);
        var header = got["sim2real-exact-case"].Attributes?.GetValueOrDefault("AWSTraceHeader");
        Ensure(header == Header, $"the accepted entry arrived with AWSTraceHeader {header}");
        var late = await Quiet(sqs, url, Math.Max(10.0, 3 * latency));
        var extra = got.Keys.Except(["sim2real-exact-case"]).Order(StringComparer.Ordinal).Concat(late).ToList();
        Ensure(extra.Count == 0, $"a refused batch entry was enqueued after all: [{string.Join(", ", extra)}]");
        var deadline = FidelityTime.StartNew();
        Dictionary<string, string> depth;
        while (true)
        {
            // the approximate counters converge after deletes; poll to the empty state
            depth = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes!;
            if (IsEmpty(depth) || deadline.Elapsed.TotalSeconds > 60.0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(IsEmpty(depth), $"the queue must be empty once the accepted message is consumed, attributes {{{string.Join(", ", depth)}}}");
    }

    private static bool IsEmpty(Dictionary<string, string> depth) =>
        depth.Count == 2 && depth["ApproximateNumberOfMessages"] == "0" && depth["ApproximateNumberOfMessagesNotVisible"] == "0";

    /// <summary>Receive and delete until every body in ``until`` arrived: (seconds taken, body -> message).</summary>
    private static async Task<(double, Dictionary<string, Message>)> Drain(AmazonSQSClient sqs, string url, HashSet<string> until, double budgetS = 60.0)
    {
        var start = FidelityTime.StartNew();
        var got = new Dictionary<string, Message>();
        while (!until.IsSubsetOf(got.Keys))
        {
            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"in {budgetS}s only [{string.Join(", ", got.Keys.Order(StringComparer.Ordinal))}] arrived, wanted [{string.Join(", ", until.Order(StringComparer.Ordinal))}]");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["AWSTraceHeader"],
            })).Messages ?? [])
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                got[m.Body] = m;
            }
        }

        return (start.Elapsed.TotalSeconds, got);
    }

    /// <summary>Bodies of every message received over ``window_s`` seconds (each one deleted).</summary>
    private static async Task<List<string>> Quiet(AmazonSQSClient sqs, string url, double windowS)
    {
        var end = FidelityTime.StartNew();
        var seen = new List<string>();
        while (end.Elapsed.TotalSeconds < windowS)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [])
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                seen.Add(m.Body);
            }
        }

        return seen;
    }
}
