// Translated from behavioral/sqs/check_standard_queue_lost_receive_stays_in_flight_until_visibility_expires.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-lost-receive-stays-in-flight-until-visibility-expires</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueLostReceiveStaysInFlightUntilVisibilityExpires
{
    private const int HideS = 30;
    private const string Attempt = "lost-response-attempt-1";

    /// <summary>
    /// A standard-queue receive whose response the consumer never uses still counts as delivered:
    /// no retry, even one repeating the FIFO-only attempt id, returns the message until its
    /// visibility timeout lapses, and the redelivery carries receive count 2 and a new handle.
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-lost-receive-stays-in-flight-until-visibility-expires")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [Category(ApplyDefaultCategoryAttribute.TimeBasedCategoryName)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-lostrecv-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Tags = new() { ["sim2real"] = "lost-receive" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var body = $"lost-{name[^8..]}";
        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;
        List<Message> first = [];
        for (var i = 0; i < 5; i++)
        {
            first = await Receive(sqs, url, 1, visibilityTimeout: HideS, attemptId: Attempt);
            if (first.Count > 0)
            {
                break;
            }
        }

        Ensure(first.Select(m => m.MessageId).SequenceEqual([sent]),
            $"the first receive returned [{string.Join(", ", first.Select(m => m.MessageId))}], expected the sent one");
        var hiddenFrom = FidelityTime.StartNew();
        Ensure(first[0].Attributes["ApproximateReceiveCount"] == "1",
            $"first delivery had receive count '{first[0].Attributes["ApproximateReceiveCount"]}'");
        var lostHandle = first[0].ReceiptHandle;

        // The consumer never saw that response; it retries with the same attempt id, then without.
        var retry = await Receive(sqs, url, 2, attemptId: Attempt);
        var plain = await Receive(sqs, url, 2);
        var retriedS = hiddenFrom.Elapsed.TotalSeconds;
        Ensure(retry.Count == 0,
            $"a standard queue replayed {retry.Count} in-flight message(s) for a repeated attempt id, " +
            $"{retriedS:F1}s into a {HideS}s visibility timeout");
        Ensure(plain.Count == 0,
            $"a plain retry returned {plain.Count} in-flight message(s), {retriedS:F1}s into a " +
            $"{HideS}s visibility timeout");

        List<Message> back = [];
        while (back.Count == 0 && hiddenFrom.Elapsed < TimeSpan.FromSeconds(HideS + 60))
        {
            back = await Receive(sqs, url, 5);
        }

        Ensure(back.Count > 0, $"the undeleted message never became visible again within {HideS + 60}s");
        Ensure(back.Select(m => m.MessageId).SequenceEqual([sent]),
            $"the redelivery returned [{string.Join(", ", back.Select(m => m.MessageId))}], expected only the sent one");
        var redelivered = back[0];
        Ensure(redelivered.Body == body, $"the redelivered body was '{redelivered.Body}'");
        Ensure(redelivered.Attributes["ApproximateReceiveCount"] == "2",
            $"the redelivery had receive count '{redelivered.Attributes["ApproximateReceiveCount"]}'; " +
            "the unused first delivery must count as a receive");
        Ensure(redelivered.ReceiptHandle != lostHandle, "the redelivery reused the receipt handle of the earlier delivery");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = redelivered.ReceiptHandle });
    }

    private static async Task<List<Message>> Receive(AmazonSQSClient sqs, string url, int waitS, int? visibilityTimeout = null, string? attemptId = null)
    {
        var request = new ReceiveMessageRequest
        {
            QueueUrl = url, WaitTimeSeconds = waitS, MaxNumberOfMessages = 10,
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        };
        if (visibilityTimeout is { } v)
        {
            request.VisibilityTimeout = v;
        }

        if (attemptId is not null)
        {
            request.ReceiveRequestAttemptId = attemptId;
        }

        return (await sqs.ReceiveMessageAsync(request)).Messages ?? [];
    }
}
