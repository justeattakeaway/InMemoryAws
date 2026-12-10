// Translated from behavioral/sqs/check_delete_message_before_any_receive_by_message_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delete-message-before-any-receive-by-message-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteMessageBeforeAnyReceiveByMessageIdRejected
{
    private const string Check = "delete-message-before-any-receive-by-message-id-rejected";

    /// <summary>
    /// A sent message cannot be deleted before it is received: DeleteMessage given its MessageId is
    /// refused, and the message's first receive still finds it, so only a receipt handle deletes.
    /// </summary>
    [Test]
    [DisplayName("sqs.delete-message-before-any-receive-by-message-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-delbyid-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        const string body = "order-ready-for-pickup";
        var messageId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;
        Ensure(Regex.IsMatch(messageId, "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$"),
            $"SendMessage returned MessageId '{messageId}', not a UUID");

        var got = await Refusal(() => sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = messageId }));
        Ensure(got == ("ReceiptHandleIsInvalid", "The input receipt handle is invalid."),
            $"DeleteMessage given the MessageId of an unreceived message gave {got}");

        // The message survived and this is its first receive.
        var deadline = FidelityTime.StartNew();
        var msgs = await Receive(sqs, url);
        while (msgs.Count == 0)
        {
            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(60), "the message sent before the refused delete never arrived");
            msgs = await Receive(sqs, url);
        }

        var seen = msgs.Select(m => (m.MessageId, m.Body)).ToList();
        Ensure(seen.SequenceEqual([(messageId, body)]),
            $"after the refused delete the queue held [{string.Join(", ", seen)}]");
        Ensure(msgs[0].Attributes["ApproximateReceiveCount"] == "1",
            $"receive count was {{{string.Join(", ", msgs[0].Attributes.Select(kv => $"'{kv.Key}': '{kv.Value}'"))}}}, expected the first receive");

        // The receipt handle from that receive deletes it: the in-flight count drains to zero while the
        // 60 s visibility timeout would still be holding an undeleted message.
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msgs[0].ReceiptHandle });
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        deadline = FidelityTime.StartNew();
        while (true)
        {
            var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
            if (counts.Count == 2 && names.All(n => counts[n] == "0"))
            {
                break;
            }

            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(45),
                $"after the receipt-handle delete the queue reports {{{string.Join(", ", counts.Select(kv => $"'{kv.Key}': '{kv.Value}'"))}}}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The (code, message) ``fn`` is refused with; a success raises, naming what came back.</summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"expected a refusal, but the call returned {result}");
    }

    private static async Task<List<Message>> Receive(AmazonSQSClient sqs, string url) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url,
            MaxNumberOfMessages = 10,
            WaitTimeSeconds = 5,
            VisibilityTimeout = 60,
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        })).Messages ?? [];
}
