// Translated from behavioral/sqs/check_attribute_name_refused_on_send_is_accepted_as_a_receive_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.attribute-name-refused-on-send-is-accepted-as-a-receive-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeNameRefusedOnSendIsAcceptedAsAReceiveFilter
{
    private const string Check = "attribute-name-refused-on-send-is-accepted-as-a-receive-filter";
    private const string BadName = "trace..id";
    private const string GoodName = "trace.id";
    private const string SendCode = "InvalidParameterValue";
    private const string SendMsg = "Message (user) attribute name must not have successive '.' characters.";

    /// <summary>
    /// An attribute name with consecutive periods is refused on SendMessage, yet as a ReceiveMessage
    /// filter it is accepted and selects nothing; the legal neighbour selects the stored attribute.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// </summary>
    [Test]
    [DisplayName("sqs.attribute-name-refused-on-send-is-accepted-as-a-receive-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-rcvfilter-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var err = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "refused",
            MessageAttributes = new() { [BadName] = new() { DataType = "String", StringValue = "abc" } },
        }));
        Ensure(err == (SendCode, SendMsg), $"SendMessage with an attribute named '{BadName}' gave {err}");

        var sent = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "kept",
            MessageAttributes = new() { [GoodName] = new() { DataType = "String", StringValue = "abc" } },
        });

        // Visibility 0 leaves the message receivable for the second filter at once.
        var unmatched = await ReceiveOne(sqs, url, [BadName], 0);
        Ensure(unmatched.MessageId == sent.MessageId,
            "the malformed filter returned a message other than the one accepted, so the refused send was enqueued");
        Ensure((unmatched.MessageAttributes is null || unmatched.MessageAttributes.Count == 0) && unmatched.MD5OfMessageAttributes is null,
            $"the filter '{BadName}' selected attributes: [{string.Join(", ", unmatched.MessageAttributes?.Keys.ToList() ?? [])}]");

        var matched = await ReceiveOne(sqs, url, [GoodName], 30);
        Ensure(matched.MessageId == sent.MessageId, "the legal filter returned another message");
        var attrs = matched.MessageAttributes ?? [];
        Ensure(attrs.Count == 1 && attrs.TryGetValue(GoodName, out var v) && v.DataType == "String" && v.StringValue == "abc"
            && v.BinaryValue is null,
            $"the filter '{GoodName}' selected {{{string.Join(", ", attrs.Select(kv => $"'{kv.Key}': ({kv.Value.DataType}, {kv.Value.StringValue})"))}}}");
        Ensure(matched.MD5OfMessageAttributes == sent.MD5OfMessageAttributes,
            $"the selected attribute's digest '{matched.MD5OfMessageAttributes}' differs from the one SendMessage returned '{sent.MD5OfMessageAttributes}'");

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = matched.ReceiptHandle });
        var rest = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageAttributeNames = ["All"],
        })).Messages ?? [];
        Ensure(rest.Count == 0,
            $"after deleting the one accepted message the queue still held {SqsFidelity.Repr(rest.Select(m => m.Body))}");
    }

    /// <summary>Poll until one message arrives under the attribute filter <paramref name="names"/>; raise on the deadline.</summary>
    private static async Task<Message> ReceiveOne(AmazonSQSClient sqs, string url, List<string> names, int visibility)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2, VisibilityTimeout = visibility,
                MessageAttributeNames = names,
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }
        }

        throw Fail($"no message arrived within 30 s under the filter {SqsFidelity.Repr(names)}");
    }
}
