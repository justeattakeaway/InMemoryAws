// Translated from behavioral/sqs/check_message_calls_resolve_a_bare_queue_name_given_as_queue_url.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.message-calls-resolve-a-bare-queue-name-given-as-queue-url</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageCallsResolveABareQueueNameGivenAsQueueUrl
{
    private const string Check = "message-calls-resolve-a-bare-queue-name-given-as-queue-url";
    private const string MissingCode = "AWS.SimpleQueueService.NonExistentQueue";
    private const string MissingText = "The specified queue does not exist.";

    /// <summary>
    /// A caller's own queue name given as QueueUrl sends, receives and deletes on that queue as its
    /// URL does, so the URL's depth reads empty after; a name no queue has is refused as missing.
    /// </summary>
    [Test]
    [DisplayName("sqs.message-calls-resolve-a-bare-queue-name-given-as-queue-url")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-msgaddr-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = name, MessageBody = "addressed-by-name" });
        var viaUrl = await FirstMessage(sqs, url);
        Ensure(viaUrl.MessageId == sent.MessageId && viaUrl.Body == "addressed-by-name",
            $"the send by name should arrive on the URL's queue: sent '{sent.MessageId}', " +
            $"received {viaUrl.MessageId} {viaUrl.Body}");
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = viaUrl.ReceiptHandle, VisibilityTimeout = 0,
        });

        var viaName = await FirstMessage(sqs, name);
        Ensure(viaName.MessageId == sent.MessageId,
            $"a receive by name should hand out the same message '{sent.MessageId}': got {viaName.MessageId} {viaName.Body}");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = name, ReceiptHandle = viaName.ReceiptHandle });
        await CountsSettle(sqs, url, "0");

        var absent = name + "-never-made";
        var got = await Refusal(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = absent, MessageBody = "stray" }));
        Ensure(got == (MissingCode, MissingText),
            $"SendMessage given a name no queue has: expected ('{MissingCode}', '{MissingText}'), " +
            $"got {got}");
        var after = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        Ensure((after.Messages ?? []).Count == 0,
            $"the refused send must not land on this queue: {string.Join(", ", (after.Messages ?? []).Select(m => m.Body))}");
    }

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

    /// <summary>The first message a long poll on address hands out within the budget.</summary>
    private static async Task<Message> FirstMessage(AmazonSQSClient sqs, string address, double budgetSeconds = 40.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = address, MaxNumberOfMessages = 1, WaitTimeSeconds = 2, VisibilityTimeout = 60,
            })).Messages ?? [];
            if (batch.Count > 0)
            {
                return batch[0];
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"no message reached '{address}' within {budgetSeconds}s");
            }
        }
    }

    /// <summary>Queue depth attributes polled until visible and in-flight counts both equal want.</summary>
    private static async Task CountsSettle(AmazonSQSClient sqs, string url, string want, double budgetSeconds = 60.0)
    {
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
            if (names.All(n => attrs[n] == want))
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"queue depth never settled at '{want}' in {budgetSeconds}s: " +
                    string.Join(", ", names.Select(n => $"{n}={attrs[n]}")));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
