// Translated from behavioral/sqs/check_change_visibility_path_only_word_account_url_refused.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.change-visibility-path-only-word-account-url-refused</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChangeVisibilityPathOnlyWordAccountUrlRefused
{
    private const string Body = "stays-hidden-after-a-refused-change";

    /// <summary>
    /// ChangeMessageVisibility with a valid receipt handle but a path-only QueueUrl whose account
    /// segment is a word is refused as InvalidAddress naming the service endpoint and leaves the
    /// message hidden; the same change on the real QueueUrl makes it receivable a second time.
    /// </summary>
    [Test]
    [DisplayName("sqs.change-visibility-path-only-word-account-url-refused")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-sqs-cmvpath-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = Body });
        var first = await Receive(sqs, url, waitS: 10, hideS: 300);
        Ensure(first.Select(m => m.MessageId).SequenceEqual([sent.MessageId]),
            $"first receive returned [{string.Join(", ", first.Select(m => m.MessageId))}], expected the sent message");
        var handle = first[0].ReceiptHandle;

        // ctx.service_url: the endpoint the client sends to, which is AWS's own here.
        var endpoint = $"https://sqs.{ctx.Region}.amazonaws.com";
        var (code, message) = await Refusal(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = $"/queue-owner/{name}", ReceiptHandle = handle, VisibilityTimeout = 0,
        }));
        var expected = $"The address {endpoint}/ is not valid for this endpoint.";
        Ensure(code == "InvalidAddress", $"a word account segment gave code '{code}'");
        Ensure(message == expected, $"InvalidAddress message was '{message}', expected '{expected}'");

        var hidden = await Receive(sqs, url, waitS: 2, hideS: 60);
        Ensure(hidden.Count == 0,
            $"the refused change made the message visible: received [{string.Join(", ", hidden.Select(m => m.MessageId))}]");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = 0 });
        var again = await Receive(sqs, url, waitS: 10, hideS: 60);
        var seen = again.Select(m => (m.MessageId, m.Body, m.Attributes!["ApproximateReceiveCount"])).ToList();
        Ensure(seen.SequenceEqual([(sent.MessageId, Body, "2")]),
            $"after the valid change the queue returned [{string.Join(", ", seen)}], expected the message with receive count 2");
    }

    /// <summary>(code, message) of the ClientError ``fn`` raises; a call that succeeds fails the check.</summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"expected a refusal, but the call returned {answer}");
    }

    /// <summary>At most one message with its receive count, hidden for ``hide_s`` seconds once received.</summary>
    private static async Task<List<Message>> Receive(AmazonSQSClient sqs, string url, int waitS, int hideS) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url,
            MaxNumberOfMessages = 1,
            WaitTimeSeconds = waitS,
            VisibilityTimeout = hideS,
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        })).Messages ?? [];
}
