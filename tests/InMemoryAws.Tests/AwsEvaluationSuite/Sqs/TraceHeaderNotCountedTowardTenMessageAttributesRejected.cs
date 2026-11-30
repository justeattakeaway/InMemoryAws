// Translated from behavioral/sqs/check_trace_header_not_counted_toward_ten_message_attributes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.trace-header-not-counted-toward-ten-message-attributes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TraceHeaderNotCountedTowardTenMessageAttributesRejected
{
    private const string Check = "trace-header-not-counted-toward-ten-message-attributes-rejected";

    /// <summary>
    /// The AWSTraceHeader system attribute sits outside the 10-attribute cap: 10 custom attributes
    /// plus the header are delivered with both, while 11 plus the header are refused as 11 attributes.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.trace-header-not-counted-toward-ten-message-attributes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-trace-cap-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var header = TraceHeader(name);
        Dictionary<string, MessageSystemAttributeValue> SystemAttributes() => new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = header } };

        var atCap = Custom(10, "at-cap");
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "ten-plus-trace", MessageAttributes = atCap, MessageSystemAttributes = SystemAttributes(),
        });

        var error = await FidelityContext.CaptureError(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "eleven-plus-trace", MessageAttributes = Custom(11, "over"), MessageSystemAttributes = SystemAttributes(),
        }));
        if (error is null)
        {
            throw Fail("the send was expected to be refused, but it returned successfully");
        }

        var over = (error.Code, error.Message);
        var expected = ("InvalidParameterValue", "Number of message attributes [11] exceeds the allowed maximum [10].");
        Ensure(over == expected, $"11 custom attributes plus the trace header were refused with {over}");

        var received = await Drain(sqs, url);
        Ensure(received.Keys.Order(StringComparer.Ordinal).SequenceEqual(["ten-plus-trace"]),
            $"the queue must hold only the accepted message; received bodies [{string.Join(", ", received.Keys.Order(StringComparer.Ordinal))}]");
        var msg = received["ten-plus-trace"];
        var values = (msg.MessageAttributes ?? []).ToDictionary(kv => kv.Key, kv => kv.Value.StringValue);
        Ensure(values.Count == atCap.Count && atCap.All(kv => values.GetValueOrDefault(kv.Key) == kv.Value.StringValue),
            $"the 10 custom attributes came back as {{{string.Join(", ", values)}}}");
        Ensure(msg.Attributes?.GetValueOrDefault("AWSTraceHeader") == header,
            $"the trace header came back as {msg.Attributes?.GetValueOrDefault("AWSTraceHeader")}, expected {header}");
    }

    /// <summary>``count`` String message attributes whose values carry ``tag``.</summary>
    private static Dictionary<string, MessageAttributeValue> Custom(int count, string tag) =>
        Enumerable.Range(0, count).ToDictionary(n => $"k{n}", n => new MessageAttributeValue { DataType = "String", StringValue = $"{tag}/{n}" });

    /// <summary>A well-formed X-Ray trace header whose root epoch is the live clock.</summary>
    private static string TraceHeader(string seed)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
        return $"Root=1-{FidelityTime.UtcNow.ToUnixTimeSeconds():x8}-{digest[..24]};Parent={digest[24..40]};Sampled=1";
    }

    /// <summary>Body -> received message, read until a receive after the first arrival comes back empty.</summary>
    private static async Task<Dictionary<string, Message>> Drain(AmazonSQSClient sqs, string url)
    {
        var seen = new Dictionary<string, Message>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < 30)
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
                MessageAttributeNames = ["All"], MessageSystemAttributeNames = ["AWSTraceHeader"],
            })).Messages ?? [];
            if (batch.Count == 0 && seen.Count > 0)
            {
                return seen;
            }

            foreach (var msg in batch)
            {
                seen[msg.Body] = msg;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        throw Fail($"the queue did not settle within 30 s; received bodies [{string.Join(", ", seen.Keys.Order(StringComparer.Ordinal))}]");
    }
}
