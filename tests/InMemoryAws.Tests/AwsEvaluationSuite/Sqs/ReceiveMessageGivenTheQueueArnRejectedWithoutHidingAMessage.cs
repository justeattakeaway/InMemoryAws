// Translated from behavioral/sqs/check_receive_message_given_the_queue_arn_rejected_without_hiding_a_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-message-given-the-queue-arn-rejected-without-hiding-a-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveMessageGivenTheQueueArnRejectedWithoutHidingAMessage
{
    private const string Check = "receive-message-given-the-queue-arn-rejected-without-hiding-a-message";

    /// <summary>
    /// ReceiveMessage given the queue's ARN as QueueUrl is refused as an invalid address and hides
    /// nothing: a long visibility timeout on it leaves the message for the URL's first receive.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-message-given-the-queue-arn-rejected-without-hiding-a-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-rcvarn-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "waiting-for-a-reader" })).MessageId;
        await VisibleDepth(sqs, url, "1");

        var got = await Refusal(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = arn, MaxNumberOfMessages = 1, VisibilityTimeout = 600, WaitTimeSeconds = 0,
        }));
        var want = ("InvalidAddress", $"The address {arn} is not valid for this endpoint.");
        Ensure(got == want, $"ReceiveMessage with the queue ARN: expected {want}, got {got}");

        // Had the refused receive taken the message, it would stay hidden for 600 s.
        await VisibleDepth(sqs, url, "1");
        var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 5, VisibilityTimeout = 30,
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        })).Messages ?? [];
        Ensure(batch.Select(m => m.MessageId).SequenceEqual([sent]),
            $"the URL's receive should hand out message '{sent}'; got [{string.Join(", ", batch.Select(m => m.MessageId))}]");
        var count = batch[0].Attributes["ApproximateReceiveCount"];
        Ensure(count == "1", $"the refused receive must not count as a delivery: receive count '{count}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = batch[0].ReceiptHandle });
    }

    /// <summary>(code, message) of the ClientError ``call()`` raises; a success fails the check.</summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"the call was expected to be refused but answered {answer}");
    }

    /// <summary>ApproximateNumberOfMessages polled until it reads ``want``.</summary>
    private static async Task<string> VisibleDepth(AmazonSQSClient sqs, string url, string want, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var depth = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"],
            })).Attributes["ApproximateNumberOfMessages"];
            if (depth == want)
            {
                return depth;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"visible depth never read '{want}' in {budgetS}s: '{depth}'");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
