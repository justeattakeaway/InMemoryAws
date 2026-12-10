// Translated from behavioral/sqs/check_queue_url_with_a_trailing_slash_addresses_the_same_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.queue-url-with-a-trailing-slash-addresses-the-same-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueueUrlWithATrailingSlashAddressesTheSameQueue
{
    /// <summary>
    /// A queue URL with a trailing slash names the same queue: an attribute set through it is read
    /// back through the plain URL, a message sent through it is received through the plain URL, and
    /// deleting that message through it empties the queue before its visibility timeout could lapse.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-url-with-a-trailing-slash-addresses-the-same-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-slashurl-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = "trailing-slash-url" } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var slashed = url + "/";

        await sqs.SetQueueAttributesAsync(slashed, new Dictionary<string, string> { ["VisibilityTimeout"] = "600" });
        await AttributeUntil(sqs, url, "VisibilityTimeout", "600");

        var ownArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes;
        var viaSlash = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = slashed, AttributeNames = ["QueueArn"] })).Attributes;
        Ensure(viaSlash.Count == ownArn.Count && viaSlash.GetValueOrDefault("QueueArn") == ownArn["QueueArn"],
            $"the slashed URL read {Show(viaSlash)}, the URL reads {Show(ownArn)}");

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = slashed, MessageBody = "pallet 9 through the slashed URL" });
        var msg = await FirstMessage(sqs, url);
        Ensure(msg.MessageId == sent.MessageId && msg.Body == "pallet 9 through the slashed URL",
            $"the plain URL received '{msg.MessageId}' '{msg.Body}', sent '{sent.MessageId}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = slashed, ReceiptHandle = msg.ReceiptHandle });
        // The 600 s visibility timeout outlasts the poll, so an ignored delete keeps a message in flight.
        await DrainedUntil(sqs, url);
    }

    private static string Show(Dictionary<string, string> attrs) =>
        "{" + string.Join(", ", attrs.Select(p => $"'{p.Key}': '{p.Value}'")) + "}";

    /// <summary>One queue attribute read at address until it equals want; raises with the last.</summary>
    private static async Task AttributeUntil(AmazonSQSClient sqs, string address, string attr, string want, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = address, AttributeNames = [attr] })).Attributes[attr];
            if (got == want)
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"{attr} at '{address}' was '{got}' after {budgetSeconds}s, want '{want}'");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Both depth counters at address read together until each is "0"; raises with the last.</summary>
    private static async Task DrainedUntil(AmazonSQSClient sqs, string address, double budgetSeconds = 60.0)
    {
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = address, AttributeNames = names })).Attributes;
            if (names.All(n => got[n] == "0"))
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"the queue's depth was {Show(got)} after {budgetSeconds}s, want both 0");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The first message received at address; raises if none arrives in the bounded wait.</summary>
    private static async Task<Message> FirstMessage(AmazonSQSClient sqs, string address, double budgetSeconds = 40.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = address, MaxNumberOfMessages = 1, WaitTimeSeconds = 2 })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"no message arrived at '{address}' within {budgetSeconds}s");
            }
        }
    }
}
