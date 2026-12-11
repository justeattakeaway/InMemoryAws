// Translated from behavioral/sqs/check_receive_wait_time_below_zero_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-wait-time-below-zero-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveWaitTimeBelowZeroRejected
{
    private const string Check = "receive-wait-time-below-zero-rejected";

    private static readonly (string, string) PerCallRefusal = (
        "InvalidParameterValue",
        "Value -1 for parameter WaitTimeSeconds is invalid. Reason: Must be >= 0 and <= 20, if provided.");

    /// <summary>
    /// A wait time below zero is refused per call and as a queue attribute, leaving the queue as it
    /// was, while the legal neighbour 1 second, the shortest long poll, is accepted and delivers.
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-wait-time-below-zero-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-waitneg-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var before = await WaitAttr(sqs, url);
        Ensure(before == "0", $"a new queue's ReceiveMessageWaitTimeSeconds was '{before}', expected '0'");

        // Per call: -1 is refused with the documented range in its message.
        var got = await Refusal(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = -1 }));
        Ensure(got == PerCallRefusal, $"ReceiveMessage(WaitTimeSeconds=-1) answered {got}");

        // Legal neighbour: a 1-second long poll on the same queue returns a message sent to it.
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "one-second-long-poll" });
        var bodies = await ReceiveBody(sqs, url, 1);
        Ensure(bodies.SequenceEqual(["one-second-long-poll"]),
            $"a WaitTimeSeconds=1 long poll returned [{string.Join(", ", bodies)}], expected the one message sent");

        // Queue attribute: -1 is refused and the attribute keeps its value.
        got = await Refusal(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = "-1" },
        }));
        var expected = ("InvalidAttributeValue", "Invalid value for the parameter ReceiveMessageWaitTimeSeconds.");
        Ensure(got == expected, $"SetQueueAttributes(ReceiveMessageWaitTimeSeconds=-1) answered {got}");
        var afterRefusal = await WaitAttr(sqs, url);
        Ensure(afterRefusal == "0", $"the refused -1 left ReceiveMessageWaitTimeSeconds at '{afterRefusal}', expected '0'");

        // Legal neighbour: the same attribute set to 1 is accepted and read back.
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = "1" },
        });

        // Attribute changes may take a while to show, so the read polls until it converges.
        var deadline = FidelityTime.StartNew();
        var afterSet = await WaitAttr(sqs, url);
        while (afterSet != "1" && deadline.Elapsed < TimeSpan.FromSeconds(60))
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            afterSet = await WaitAttr(sqs, url);
        }

        Ensure(afterSet == "1", $"ReceiveMessageWaitTimeSeconds read back '{afterSet}' after setting '1'");
    }

    /// <summary>``(code, message)`` of the error ``fn`` raises; a success raises AssertionError.</summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"the call was expected to be refused but succeeded: {answer}");
    }

    private static async Task<string> WaitAttr(AmazonSQSClient sqs, string url) =>
        (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ReceiveMessageWaitTimeSeconds"],
        })).Attributes["ReceiveMessageWaitTimeSeconds"];

    /// <summary>Bodies from long polls of ``wait_s`` seconds, until one arrives or the budget ends.</summary>
    private static async Task<List<string>> ReceiveBody(AmazonSQSClient sqs, string url, int waitS, double budgetS = 30.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = waitS, MaxNumberOfMessages = 1 });
            var bodies = (got.Messages ?? []).Select(m => m.Body).ToList();
            if (bodies.Count > 0 || deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                return bodies;
            }
        }
    }
}
