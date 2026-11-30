// Translated from behavioral/sqs/check_create_queue_unknown_or_miscased_attribute_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-unknown-or-miscased-attribute-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueueUnknownOrMiscasedAttributeKeyRejected
{
    private const string Check = "create-queue-unknown-or-miscased-attribute-key-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// CreateQueue refuses an attribute key outside the documented set, and a legal key spelled in
    /// the wrong case, creating no queue; the same create with only the legal key makes a usable queue.
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-unknown-or-miscased-attribute-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-cqkey-");
        Dictionary<string, string> Labels() => new() { ["sim2real"] = Check };

        var unknown = await Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Tags = Labels(),
            Attributes = new() { ["VisibilityTimeout"] = "45", ["MessageColour"] = "teal" },
        }));
        Ensure(unknown == ("InvalidAttributeName", "Unknown Attribute MessageColour."),
            $"CreateQueue with the key MessageColour answered {unknown}");

        var miscased = await Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Tags = Labels(), Attributes = new() { ["visibilitytimeout"] = "45" },
        }));
        Ensure(miscased == ("InvalidAttributeName", "Unknown Attribute visibilitytimeout."),
            $"CreateQueue with the lower-cased key visibilitytimeout answered {miscased}");

        var absent = await Refusal(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name }));
        Ensure(absent == (Gone, "The specified queue does not exist."),
            $"after two refused creates GetQueueUrl answered {absent}, expected {Gone}");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Tags = Labels(), Attributes = new() { ["VisibilityTimeout"] = "45" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["VisibilityTimeout"] })).Attributes!;
        Ensure(attrs.GetValueOrDefault("VisibilityTimeout") == "45",
            $"the accepted create stored VisibilityTimeout {attrs.GetValueOrDefault("VisibilityTimeout")}, expected '45'");

        var body = $"probe {name}";
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        var bodies = await ReceiveBody(sqs, url);
        Ensure(bodies.SequenceEqual([body]), $"the queue made by the legal create returned [{string.Join(", ", bodies)}]");
    }

    /// <summary>(code, message) of the ClientError ``call`` raises; a success raises AssertionError.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the call was expected to be refused but returned {answer}");
    }

    /// <summary>Bodies received from ``url``, polling until one arrives or the deadline passes.</summary>
    private static async Task<List<string>> ReceiveBody(AmazonSQSClient sqs, string url, double deadlineS = 30.0)
    {
        var end = FidelityTime.StartNew();
        while (true)
        {
            var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 5 });
            var bodies = (got.Messages ?? []).Select(m => m.Body).ToList();
            if (bodies.Count > 0 || end.Elapsed.TotalSeconds > deadlineS)
            {
                return bodies;
            }
        }
    }
}
