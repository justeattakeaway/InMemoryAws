// Translated from behavioral/sqs/check_send_message_system_attribute_name_in_wrong_case_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-system-attribute-name-in-wrong-case-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageSystemAttributeNameInWrongCaseRejected
{
    private const string Check = "send-message-system-attribute-name-in-wrong-case-rejected";
    private const string WrongCase = "awstraceheader";

    /// <summary>
    /// System attribute names are case-sensitive: 'awstraceheader' is refused by SendMessage and
    /// enqueues nothing, while the same header under 'AWSTraceHeader' is delivered with it.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-system-attribute-name-in-wrong-case-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sysattr-case-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var header = $"Root=1-{FidelityTime.UtcNow.ToUnixTimeSeconds():x8}-{Guid.NewGuid().ToString("N")[..24]};" +
            $"Parent={Guid.NewGuid().ToString("N")[..16]};Sampled=1";
        const string group = "orders";

        var error = await FidelityContext.CaptureError(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "sim2real-wrong-case", MessageDeduplicationId = "wrong-case",
            MessageSystemAttributes = new() { [WrongCase] = new() { DataType = "String", StringValue = header } },
            MessageGroupId = group,
        }));
        if (error is null)
        {
            throw Fail("the send was expected to be refused, but it returned successfully");
        }

        var got = (error.Code, error.Message);
        Ensure(got == ("InvalidParameterValue", $"Message system attribute name '{WrongCase}' is invalid."),
            $"SendMessage with system attribute '{WrongCase}' was answered with {got}");

        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "sim2real-right-case", MessageDeduplicationId = "right-case",
            MessageSystemAttributes = new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = header } },
            MessageGroupId = group,
        });

        // One message group: the first message delivered is the first one the queue accepted.
        var first = await FirstMessage(sqs, url);
        Ensure(first.Body == "sim2real-right-case", $"the first message in the group is '{first.Body}'; the refused send was enqueued");
        var carried = first.Attributes?.GetValueOrDefault("AWSTraceHeader");
        Ensure(carried == header, $"the delivered message carries AWSTraceHeader {carried}, not {header}");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = first.ReceiptHandle });
    }

    /// <summary>Long-poll the queue until one message arrives; return it with its system attributes.</summary>
    private static async Task<Message> FirstMessage(AmazonSQSClient sqs, string url, double budgetS = 60.0)
    {
        var stop = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10, MessageSystemAttributeNames = ["AWSTraceHeader"],
            })).Messages ?? [];
            if (got.Count > 0)
            {
                return got[0];
            }

            if (stop.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no message arrived within {budgetS:F0}s");
            }
        }
    }
}
