// Translated from behavioral/sqs/check_long_poll_dequeues_every_message_one_per_call_until_all_are_in_flight.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.long-poll-dequeues-every-message-one-per-call-until-all-are-in-flight</summary>
[Category("AwsEvaluationSuite")]
public sealed class LongPollDequeuesEveryMessageOnePerCallUntilAllAreInFlight
{
    private const string Check = "long-poll-dequeues-every-message-one-per-call-until-all-are-in-flight";
    private static readonly string[] Bodies = ["north", "south", "east", "west"];

    /// <summary>
    /// Long polling queries every server: each single-message long poll returns one more queued
    /// message, never a false empty answer, and it answers empty only once every message is in flight.
    /// </summary>
    [Test]
    [DisplayName("sqs.long-poll-dequeues-every-message-one-per-call-until-all-are-in-flight")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sqs-lpdrain-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var sent = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var body in Bodies)
        {
            sent[(await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId] = body;
        }

        await PollCounts(sqs, url, (Bodies.Length.ToString(CultureInfo.InvariantCulture), "0"));

        var received = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var call = 1; call <= Bodies.Length; call++)
        {
            // The maximum wait: the guide warns that a short wait can still answer empty.
            var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 20, VisibilityTimeout = 600,
            })).Messages ?? [];
            Ensure(messages.Count == 1,
                $"long poll {call} of {Bodies.Length} returned {messages.Count} messages with " +
                $"{Bodies.Length - received.Count} still queued: [{string.Join(", ", messages.Select(m => m.Body))}]");
            var message = messages[0];
            Ensure(!received.ContainsKey(message.MessageId),
                $"long poll {call} returned an already-received message again: '{message.Body}'");
            received[message.MessageId] = message.Body;
        }

        Ensure(received.Count == sent.Count && received.All(kv => sent.TryGetValue(kv.Key, out var b) && b == kv.Value),
            $"the long polls returned [{string.Join(", ", received.Values.Order(StringComparer.Ordinal))}], expected every sent body " +
            $"[{string.Join(", ", sent.Values.Order(StringComparer.Ordinal))}] under its own MessageId");

        // Every message is now in flight, so a long poll has nothing to return before its wait expires.
        var leftover = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 3 })).Messages ?? [];
        Ensure(leftover.Count == 0,
            $"a long poll with every message in flight returned [{string.Join(", ", leftover.Select(m => m.Body))}]");
        await PollCounts(sqs, url, ("0", Bodies.Length.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>(visible, in flight) as the queue's approximate counters report them.</summary>
    private static async Task<(string, string)> Counts(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
    }

    /// <summary>Read the counters until they equal ``want``; raise quoting the last read otherwise.</summary>
    private static async Task<(string, string)> PollCounts(AmazonSQSClient sqs, string url, (string, string) want, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = await Counts(sqs, url);
            if (got == want)
            {
                return got;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"queue counters (visible, in flight) stayed {got}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
