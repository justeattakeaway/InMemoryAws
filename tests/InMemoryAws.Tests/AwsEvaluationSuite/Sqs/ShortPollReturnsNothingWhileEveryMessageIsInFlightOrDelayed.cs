// Translated from behavioral/sqs/check_short_poll_returns_nothing_while_every_message_is_in_flight_or_delayed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.short-poll-returns-nothing-while-every-message-is-in-flight-or-delayed</summary>
[Category("AwsEvaluationSuite")]
public sealed class ShortPollReturnsNothingWhileEveryMessageIsInFlightOrDelayed
{
    private const int DelayS = 15;

    /// <summary>
    /// A short-poll receive on a queue whose only messages are one in flight and one delayed
    /// returns no message, and both are returned once the in-flight one is released and the delay
    /// elapses.
    /// </summary>
    [Test]
    [DisplayName("sqs.short-poll-returns-nothing-while-every-message-is-in-flight-or-delayed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-shortheld-"),
            Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = "0", ["VisibilityTimeout"] = "120" },
            Tags = new() { ["sim2real"] = "short-poll-held" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var token = Guid.NewGuid().ToString("N")[..10];
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = $"held-{token}" });
        List<Message> held = [];
        var deadline = FidelityTime.StartNew();
        while (held.Count == 0)
        {
            held = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 1 })).Messages ?? [];
            if (held.Count == 0 && deadline.Elapsed > TimeSpan.FromSeconds(30))
            {
                throw Fail("the first message was not received within 30s");
            }
        }

        Ensure(held[0].Body == $"held-{token}", $"received '{held[0].Body}', sent held-{token}");
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = $"late-{token}", DelaySeconds = DelayS });

        async Task<(string, string, string)> Counts()
        {
            var a = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible", "ApproximateNumberOfMessagesDelayed"],
            })).Attributes;
            return (a["ApproximateNumberOfMessages"], a["ApproximateNumberOfMessagesNotVisible"], a["ApproximateNumberOfMessagesDelayed"]);
        }

        await Until(Counts, ("0", "1", "1"), budgetS: 45, what: "visible, in-flight and delayed counts");

        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10 });
        Ensure(resp.Messages is null or { Count: 0 },
            "no message is visible, yet the short poll returned " +
            $"[{string.Join(", ", (resp.Messages ?? []).Select(m => m.Body))}]");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = held[0].ReceiptHandle, VisibilityTimeout = 0 });
        var bodies = new HashSet<string>(StringComparer.Ordinal);
        deadline = FidelityTime.StartNew();

        // Long polls here: the collection must reach every server, unlike the short poll under test.
        while (!bodies.SetEquals([$"held-{token}", $"late-{token}"]))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(DelayS + 30))
            {
                throw Fail($"only [{string.Join(", ", bodies.Order(StringComparer.Ordinal))}] became receivable after release and delay");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }
    }

    /// <summary>Poll ``read()`` until it equals ``want``; raise naming the last value otherwise.</summary>
    private static async Task<T> Until<T>(Func<Task<T>> read, T want, double budgetS, string what)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = await read();
            if (EqualityComparer<T>.Default.Equals(got, want))
            {
                return got;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{what}: expected {want} within {budgetS}s, last read {got}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
