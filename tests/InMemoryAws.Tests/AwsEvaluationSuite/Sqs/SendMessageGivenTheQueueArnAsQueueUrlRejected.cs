// Translated from behavioral/sqs/check_send_message_given_the_queue_arn_as_queue_url_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-given-the-queue-arn-as-queue-url-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageGivenTheQueueArnAsQueueUrlRejected
{
    private const string Check = "send-message-given-the-queue-arn-as-queue-url-rejected";
    private const string BadAddress = "InvalidAddress";

    /// <summary>
    /// SendMessage addresses a queue by its URL: the queue's own ARN given as QueueUrl is refused
    /// as an address invalid for the endpoint and enqueues nothing; the same send to the URL arrives.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-given-the-queue-arn-as-queue-url-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-arnaddr-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        Ensure(arn == $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{name}", $"QueueArn has an unexpected form: '{arn}'");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "through-the-url" });
        var got = await Refusal(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = arn, MessageBody = "through-the-arn" }));
        var want = (BadAddress, $"The address {arn} is not valid for this endpoint.");
        Ensure(got == want, $"SendMessage with the queue ARN as QueueUrl: expected {want}, got {got}");

        var bodies = await Drain(sqs, url);
        Ensure(bodies.SequenceEqual(["through-the-url"]),
            $"only the send to the URL may be enqueued; the queue handed out {Show(bodies)}");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "through-the-arn" });
        var again = await Drain(sqs, url);
        Ensure(again.SequenceEqual(["through-the-arn"]),
            $"the refused body sent to the URL should be delivered once; got {Show(again)}");
    }

    private static string Show(List<string> bodies) => "[" + string.Join(", ", bodies.Select(b => $"'{b}'")) + "]";

    /// <summary>(code, message) of the ClientError call() raises; a success fails the check.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the call was expected to be refused but answered {answer}");
    }

    /// <summary>Every body the queue hands out until two empty long polls in a row, deleting each.</summary>
    private static async Task<List<string>> Drain(AmazonSQSClient sqs, string url, double budgetSeconds = 40.0)
    {
        List<string> bodies = [];
        var empties = 0;
        var deadline = FidelityTime.StartNew();
        while (empties < 2 && deadline.Elapsed < TimeSpan.FromSeconds(budgetSeconds))
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            empties = batch.Count > 0 ? 0 : empties + 1;
            foreach (var msg in batch)
            {
                bodies.Add(msg.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return bodies;
    }
}
