// Translated from behavioral/sqs/check_receive_message_ignores_a_system_attribute_name_outside_the_enum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-message-ignores-a-system-attribute-name-outside-the-enum</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveMessageIgnoresASystemAttributeNameOutsideTheEnum
{
    private const string Check = "receive-message-ignores-a-system-attribute-name-outside-the-enum";

    // A queue attribute name, which is not one of the message system attribute names.
    private const string ForeignName = "QueueArn";
    private const int ReceiveDeadlineS = 60;

    /// <summary>
    /// ReceiveMessage naming a system attribute outside the message attribute names still delivers,
    /// returning only the valid names asked for; each such receive counts toward ApproximateReceiveCount.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-message-ignores-a-system-attribute-name-outside-the-enum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sysattr-foreign-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "foreign system attribute name" });
        var mid = sent.MessageId;

        var first = await Take(sqs, url, ["ApproximateReceiveCount", ForeignName], mid);
        Ensure(IsExactly(first.Attributes, ("ApproximateReceiveCount", "1")),
            $"a receive naming ApproximateReceiveCount and {ForeignName} returned attributes {Show(first.Attributes)}");
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = first.ReceiptHandle, VisibilityTimeout = 0 });

        var second = await Take(sqs, url, [ForeignName], mid);
        Ensure(second.Attributes is null or { Count: 0 },
            $"a receive naming only {ForeignName} returned attributes {Show(second.Attributes)}");
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = second.ReceiptHandle, VisibilityTimeout = 0 });

        var third = await Take(sqs, url, ["ApproximateReceiveCount"], mid);
        Ensure(IsExactly(third.Attributes, ("ApproximateReceiveCount", "3")),
            $"after two earlier deliveries the third receive reported {Show(third.Attributes)}");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = third.ReceiptHandle });
    }

    private static bool IsExactly(Dictionary<string, string>? attributes, (string Key, string Value) only) =>
        attributes is { Count: 1 } && attributes.GetValueOrDefault(only.Key) == only.Value;

    private static string Show(Dictionary<string, string>? attributes) =>
        attributes is null ? "None" : $"{{{string.Join(", ", attributes)}}}";

    /// <summary>Long-poll until the message ``message_id`` is delivered, asking for system ``names``.</summary>
    private static async Task<Message> Take(AmazonSQSClient sqs, string url, List<string> names, string messageId)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed.TotalSeconds < ReceiveDeadlineS)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MessageSystemAttributeNames = names, WaitTimeSeconds = 5, VisibilityTimeout = 60,
            })).Messages ?? [];
            if (got.Count > 0)
            {
                Ensure(got[0].MessageId == messageId, $"received MessageId {got[0].MessageId}, the queue holds only {messageId}");
                return got[0];
            }
        }

        throw Fail($"message {messageId} was not delivered within {ReceiveDeadlineS}s");
    }
}
